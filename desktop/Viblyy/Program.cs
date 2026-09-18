// Viblyy Desktop. D1 gives it a place to live and nothing else: the project builds
// against Viblyy.Audio, so D2 — the inbox and `viblyy signal` — starts from a program
// that compiles rather than from an empty folder. The plan and its order are in
// docs/desktop.md.

Console.Error.WriteLine("""
    viblyy: nothing here yet.

    The app is being built in steps - see docs/desktop.md, "Viblyy Desktop - the plan".
    Until then, vibly-probe is the tool that ducks and restores by hand.
    """);
return 1;
