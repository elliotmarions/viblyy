namespace Viblyy;

/// <summary>What one child of the Code tab's message list is, as far as the answer goes.</summary>
public enum TailKind
{
    /// <summary>The end of the turn before, or your message: "Message actions", "Message N".</summary>
    Boundary,
    /// <summary>A tool row: "Ran 2 commands", "Read a file".</summary>
    Tool,
    /// <summary>Claude's text: a paragraph, a list, a table, a code block.</summary>
    Content,
    /// <summary>The row at the very bottom while Claude works, with the elapsed time in it.</summary>
    Working,
}

/// <param name="Height">In logical pixels (96 dpi), so the thresholds hold at any scale.</param>
/// <param name="Block">A list, a table or a code block: something an aside between two tools never is.</param>
public readonly record struct TailItem(TailKind Kind, double Height, bool Block = false);

/// <summary>
/// "As it arrives" for Claude Code, read from Claude Desktop's Code tab: the moment Claude's
/// answer appears on screen. Pure, like <see cref="StopButtonTurns"/> — what was seen in, a
/// word out.
///
/// No hook fires when an answer starts, and the Code tab does not stream: measured
/// 2026-09-22, the whole final answer (1733 characters, 485 px) appeared between two looks
/// 200 ms apart, 11 s after the last tool and 1.1 s before <c>Stop</c>. Until then the tab
/// shows only the working row. So this is the earliest the answer can be seen, by anyone.
///
/// The hard part is telling the answer from an aside — the line Claude writes before a tool
/// call. Both are text after the last tool row. Asides measured 23–73 px, so the answer is
/// text after the last tool that is taller than an aside, or holds a list, a table or a code
/// block. Waiting to see whether a tool follows does not work: one followed its aside 0.84 s
/// later, and the answer shows 0.08–1.1 s before <c>Stop</c> — by the time the wait is over
/// the hook has said it. A short answer is left to <c>Stop</c>. An aside that passes for an
/// answer anyway is taken back by the tool row that follows: <c>working</c>, and the music
/// comes back.
///
/// Only the bottom of the list is trusted, and it is recognised by the working row being the
/// last child. Scrolled up, the list renders another part of the conversation, and what is
/// seen then says nothing about the turn.
/// </summary>
public sealed class CodeTabAnswers
{
    /// <summary>Taller than the tallest aside measured (73 px) by two lines.</summary>
    public const double MinAnswerHeight = 120;

    private int _tools = -1;

    /// <summary>The answer of this turn has been announced, and nothing has taken it back.</summary>
    public bool Announced { get; private set; }

    /// <summary>
    /// One look. <paramref name="running"/> is the tab's Stop button; <paramref name="children"/>
    /// the message list, top to bottom. Returns <c>answer</c>, <c>working</c> or null.
    /// </summary>
    public string? Observe(bool running, IReadOnlyList<TailItem> children)
    {
        if (!running)
        {
            Forget();
            return null;
        }

        // The bottom is not rendered: scrolled up, or the tab is between two layouts.
        if (children.Count == 0 || children[^1].Kind != TailKind.Working) return null;

        var start = 0;
        for (var i = children.Count - 1; i >= 0; i--)
            if (children[i].Kind == TailKind.Boundary) { start = i + 1; break; }

        var tools = 0;
        var lastTool = start - 1;
        for (var i = start; i < children.Count; i++)
            if (children[i].Kind == TailKind.Tool) { tools++; lastTool = i; }

        // Fewer tools than last time is a new turn: the queue sent the next message without
        // the Stop button ever going away.
        if (tools < _tools) Forget();

        string? said = null;
        if (tools > _tools)
        {
            if (_tools >= 0 && Announced)
            {
                Announced = false;
                said = "working";
            }
            _tools = tools;
        }

        double height = 0;
        var block = false;
        for (var i = lastTool + 1; i < children.Count; i++)
        {
            if (children[i].Kind != TailKind.Content) continue;
            height += children[i].Height;
            block |= children[i].Block;
        }

        if (Announced || said is not null) return said;
        if (block || height >= MinAnswerHeight)
        {
            Announced = true;
            return "answer";
        }
        return null;
    }

    public void Forget()
    {
        _tools = -1;
        Announced = false;
    }
}
