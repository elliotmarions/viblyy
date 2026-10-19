namespace Viblyy;

/// <summary>
/// The end of an answer in a minimised Claude Desktop, read off its CPU — step D6b. Pure,
/// like <see cref="StopButtonTurns"/>: a sample and a clock in, a yes or a no out.
///
/// A minimised Claude Desktop does not update its accessibility tree, flashes nothing and
/// changes no title, and it announces the answer on the phone rather than on Windows. What
/// does move is its CPU. Measured 2026-09-19 over four chat turns (architecture.md, "The
/// taskbar and the title"): 0.0–0.1 % while the model thinks, a steady 0.3–0.9 % while the
/// answer streams, and 0.0–0.1 % again once it is done. The step down came before the person
/// knew in all four.
///
/// So an answer has ended when a stretch of <see cref="Plateau"/> has been seen in this turn
/// and is followed by <see cref="Quiet"/> seconds in a row at or below <see cref="QuietAt"/>.
/// Quiet before any plateau is the model thinking, not an end. The seconds just after a
/// minimise are ignored, because minimising itself costs a few percent for a second or two,
/// and a naive rule read the decay after it as a plateau.
///
/// A heuristic, and n=4 on one machine. An answer that pauses mid-stream for a search looks
/// like an end, and nothing here can tell. The caller logs every end it takes from here.
/// </summary>
public sealed class MinimisedAnswer
{
    /// <summary>Seconds in a row inside the streaming band before the answer counts as streaming.</summary>
    public const int Plateau = 5;

    /// <summary>Seconds in a row at or below <see cref="QuietAt"/> that end an answer.</summary>
    public const int Quiet = 3;

    /// <summary>
    /// Seconds of quiet that end an answer while Claude Desktop's cache is being read, which
    /// gives the exact end (<see cref="ChatCache"/>). The CPU is then only the safety net, and
    /// must not beat the cache to it: long answers streamed at 0-0.5 % with quiet runs of 3-4 s,
    /// and a 3-second rule ended them 15-23 s early (measured 2026-09-21).
    /// </summary>
    public const int QuietBehindCache = 20;

    /// <summary>The streaming band, measured at 0.3–0.9 %. Above it is a spike: a minimise, a restore, a repaint.</summary>
    /// Its floor sits between one scheduler tick and two: on 12 cores a tick in a second is
    /// 0.13 %, and two read 0.25 or 0.26 depending on where the second falls.
    public const double StreamingFrom = 0.2;
    public const double StreamingTo = 3.0;

    /// <summary>Measured at 0.0–0.1 % before and after the answer.</summary>
    public const double QuietAt = 0.15;

    /// <summary>Minimising costs 3–12 % for a second or two; this is how long that is left to settle.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The numbers the rule reads by, for one app. Claude Desktop's are the constants above.
    /// Another app streams at another level: the ChatGPT app at 2.2–9 % and idles at 0.6–2.3 %
    /// (<see cref="ChatGptWatcher"/>).
    /// </summary>
    public sealed record Shape(double StreamingFrom, double StreamingTo, double QuietAt, int Plateau, int Quiet);

    public static readonly Shape Claude = new(StreamingFrom, StreamingTo, QuietAt, Plateau, Quiet);

    private readonly Shape _shape;

    public MinimisedAnswer(Shape? shape = null) => _shape = shape ?? Claude;

    /// <summary>The seconds of quiet that end an answer for this app, when nothing else says so.</summary>
    public int QuietSeconds => _shape.Quiet;

    private bool _streamed;
    private int _run;
    private bool _gap;
    private int _quiet;
    private DateTimeOffset? _minimisedAt;
    private int _frontRun;

    /// <summary>
    /// One second of the app's CPU with its window in front, where its button says the end and
    /// nothing is decided here. It only counts toward the stream: an answer that streamed in
    /// front and was covered after it was done is quiet from the first covered second, so no
    /// stream was seen while covered and the turn never ended (the ChatGPT app on a Mac,
    /// 2026-10-19, the window to and fro while the answer streamed). The price: three seconds
    /// of anything else in the band in front, a scroll or a repaint, count as a stream too, and
    /// a model still thinking when the window is covered after them ends three quiet seconds in.
    /// </summary>
    public void SeenInFront(double cpu)
    {
        if (cpu > _shape.StreamingFrom && cpu < _shape.StreamingTo)
        {
            if (++_frontRun >= _shape.Plateau) _streamed = true;
        }
        else _frontRun = 0;
    }

    /// <summary>
    /// One second of Claude Desktop's CPU while it is minimised, in percent of the whole
    /// machine. True when the answer has ended; the turn is then over and this starts again.
    /// </summary>
    public bool Sample(double cpu, DateTimeOffset now, int? quiet = null)
    {
        _minimisedAt ??= now;
        if (now - _minimisedAt < Settle) return false;

        if (cpu > _shape.StreamingFrom && cpu < _shape.StreamingTo)
        {
            _quiet = 0;
            _gap = false;
            if (++_run >= _shape.Plateau) _streamed = true;
            return false;
        }

        // One second out of the band does not break a stream; two in a row do. The CPU is
        // read in scheduler ticks, and on 12 cores one tick in a second is 0.13 %: a short
        // web-search answer (2026-09-21) streamed 4 s, dipped one tick, streamed on, and a
        // rule that wanted 5 s in a row never saw it stream at all.
        if (_gap) _run = 0;
        _gap = true;
        if (cpu >= _shape.StreamingTo) return false;   // a spike says nothing either way
        if (cpu > _shape.QuietAt || !_streamed)
        {
            _quiet = 0;
            return false;
        }

        if (++_quiet < (quiet ?? _shape.Quiet)) return false;
        Reset();
        return true;
    }

    /// <summary>
    /// The window is shown again. The runs start over at the next minimise, but a plateau
    /// already seen still stands: the answer was streaming, whatever the window did since.
    /// </summary>
    public void Restored()
    {
        _run = 0;
        _gap = false;
        _quiet = 0;
        _minimisedAt = null;
    }

    /// <summary>A turn began or ended. Nothing seen in the last one says anything about the next.</summary>
    public void Reset()
    {
        Restored();
        _streamed = false;
        _frontRun = 0;
    }
}
