using System.Runtime.InteropServices;

namespace Clipper.GuidedTest;

/// <summary>The guide in a terminal. Ctrl+C asks to stop, so that it can't end the program in the middle of a save.</summary>
internal sealed partial class TerminalScreen : IGuideScreen
{
    public TerminalScreen() => Console.TreatControlCAsInput = true;

    public void Say(string line) => Console.WriteLine(line);

    public string Ask(string question)
    {
        Console.WriteLine();
        Console.Write($"{question} ");
        Forget();
        string typed = "";
        while (true)
        {
            ConsoleKeyInfo key = Next();
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return typed.Trim().ToLowerInvariant();
            }

            if (key.Key == ConsoleKey.Backspace && typed.Length > 0)
            {
                typed = typed[..^1];
                Console.Write("\b \b");
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed += key.KeyChar;
                Console.Write(key.KeyChar);
            }
        }
    }

    public char Choose(string question, string letters)
    {
        Console.WriteLine();
        Console.Write($"  {question}: ");
        Forget();
        while (true)
        {
            char letter = char.ToLowerInvariant(Next().KeyChar);
            if (letters.Contains(letter))
            {
                Console.WriteLine(char.ToUpperInvariant(letter));
                return letter;
            }
        }
    }

    public void Watch(int? virtualKey, string? name)
    {
        Console.Write("  Try it now, then press Enter. Received: ");
        Forget();
        bool wasDown = false;
        if (virtualKey is { } start)
        {
            _ = GetAsyncKeyState(start); // forgets earlier presses
        }

        while (true)
        {
            if (virtualKey is { } code)
            {
                short state = GetAsyncKeyState(code);
                bool isDown = state < 0;
                if (isDown != wasDown || (!isDown && (state & 1) != 0))
                {
                    Console.Write($"[{name} {(isDown ? "down" : wasDown ? "up" : "pressed")}] ");
                }

                wasDown = isDown;
            }

            if (!Console.KeyAvailable)
            {
                Thread.Sleep(5);
                continue;
            }

            ConsoleKeyInfo key = Next();
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return;
            }

            Console.Write(char.IsControl(key.KeyChar) ? $"[{key.Key}] " : $"{key.KeyChar} ");
        }
    }

    private static ConsoleKeyInfo Next()
    {
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        return key is { Key: ConsoleKey.C, Modifiers: ConsoleModifiers.Control } ? throw new StopRequestedException() : key;
    }

    /// <summary>What was pressed before a question doesn't answer it.</summary>
    private static void Forget()
    {
        while (Console.KeyAvailable)
        {
            _ = Console.ReadKey(intercept: true);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int virtualKey);
}
