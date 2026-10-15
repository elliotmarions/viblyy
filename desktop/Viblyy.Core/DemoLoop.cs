namespace Viblyy;

/// <summary>
/// What the demo's window shows at a moment: the question sent, the answer as far as it is
/// written, what is typed in the field, and the music.
/// </summary>
/// <param name="Up">0 while the music is down and 1 while it is up, between them on its way.</param>
/// <param name="Ducked">What the readout says, which changes at once, as the site's does.</param>
public readonly record struct DemoScene(string Question, string Answer, bool Thinking, bool Caret, string Typed, double Up, bool Ducked);

/// <summary>
/// viblyy.com's demo (site/index.html, "demo window") as a matter of the time alone, for the
/// picture on the sign-in and the welcome of both apps (their DemoStage). A question is typed
/// and sent, and the music comes up; the answer is written a word at a time while it plays;
/// the answer is done and the music steps back; then the next question. The questions and
/// answers are the site's (<see cref="WindowText.DemoTurns"/>), and so is the pace.
///
/// The site runs it as a loop that sleeps and draws lots. Here the same loop is a sum, so a
/// moment of it can be drawn twice alike, a picture taken of it, and its order tested.
/// </summary>
public static class DemoLoop
{
    // The site's pace, in milliseconds: the first look, a letter of the question, the pause
    // before it is sent, the dots before the first word, a word of the answer (the site
    // draws 62 to 102 by lot; this is the middle), the pause before the music steps back,
    // and the reading.
    public const double Hold = 2600, PerLetter = 34, BeforeSend = 450, Thinking = 1100, PerWord = 82, BeforeDown = 350, Reading = 3800;

    /// <summary>The music's way up or down, and how often a bar takes a new height.</summary>
    public const double FadeMs = 1100, BarMs = 210;

    public const int Bars = 9;

    private static (string Question, string Answer)[] Turns => WindowText.DemoTurns;

    /// <summary>How long a turn takes, from the first letter typed to the end of the reading.</summary>
    public static double Length(int turn) =>
        Turns[turn].Question.Length * PerLetter + BeforeSend + Thinking + Turns[turn].Answer.Split(' ').Length * PerWord + BeforeDown + Reading;

    /// <summary>
    /// It opens as the site does, on the first answer read and the music down; then the
    /// turns follow each other for good, the second first.
    /// </summary>
    public static DemoScene At(double ms)
    {
        if (ms < Hold) return new(Turns[0].Question, Turns[0].Answer, false, false, "", 0, true);
        var v = (ms - Hold) % Enumerable.Range(0, Turns.Length).Sum(Length);
        var turn = 1 % Turns.Length;
        while (v >= Length(turn))
        {
            v -= Length(turn);
            turn = (turn + 1) % Turns.Length;
        }
        var before = Turns[(turn + Turns.Length - 1) % Turns.Length];
        var (question, answer) = Turns[turn];

        // Typed while the answer before it is still up and the music still down.
        var sendAt = question.Length * PerLetter + BeforeSend;
        if (v < sendAt)
            return new(before.Question, before.Answer, false, false, question[..Math.Min(question.Length, (int)(v / PerLetter) + 1)], 0, true);

        var words = answer.Split(' ');
        double writeAt = sendAt + Thinking, doneAt = writeAt + words.Length * PerWord, downAt = doneAt + BeforeDown;
        var up = v < downAt ? Ease((v - sendAt) / FadeMs) : 1 - Ease((v - downAt) / FadeMs);
        if (v < writeAt) return new(question, "", true, false, "", up, false);
        if (v < doneAt)
            return new(question, string.Join(' ', words, 0, Math.Min(words.Length, (int)((v - writeAt) / PerWord) + 1)), false, true, "", up, false);
        return new(question, answer, false, false, "", up, v >= downAt);
    }

    /// <summary>Slow, fast, slow: the site's curve for the bars on their way up or down.</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    /// <summary>
    /// A number from 0 to 1 that is the same every time for the same bar and beat: the site
    /// draws by lot, and a picture has to be drawn twice alike.
    /// </summary>
    public static double Lot(int bar, int beat)
    {
        unchecked
        {
            var h = (uint)(bar * 374761393 + beat * 668265263);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (double)0x1000000;
        }
    }

    /// <summary>
    /// How tall a bar stands, as a part of the room it has: a new height by lot five times a
    /// second while the music plays, and low and nearly still while it is down.
    /// </summary>
    /// <param name="low">How far down the music goes, as a part of its volume.</param>
    public static double Bar(int bar, double ms, double up, double low)
    {
        var beat = (int)(ms / BarMs);
        var toNext = 1 - Math.Pow(1 - (ms - beat * BarMs) / BarMs, 3);
        double was = 0.35 + Lot(bar, beat - 1) * 0.65, now = 0.35 + Lot(bar, beat) * 0.65;
        var wobble = was + (now - was) * toNext;
        var down = 0.55 + wobble * 0.45;
        return Math.Max(0.04, (low + (1 - low) * up) * (down + (wobble - down) * up));
    }

    /// <summary>How lit one of the three dots before the first word is, from 0.4 to 1, each a little after the one before.</summary>
    public static double Dot(int dot, double ms)
    {
        var beat = (ms / 1000 - dot * 0.15) % 1;
        if (beat < 0) beat += 1;
        return 0.4 + 0.6 * (1 - Math.Abs(2 * beat - 1));
    }

    /// <summary>The caret at the end of the answer being written: on for half of every nine tenths of a second.</summary>
    public static bool CaretLit(double ms) => ms % 900 < 450;
}
