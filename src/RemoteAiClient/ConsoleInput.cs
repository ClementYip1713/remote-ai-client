using System.Text;

namespace RemoteAiClient;

public static class ConsoleInput
{
    /// <summary>Read a secret with masked echo. Falls back to a plain line read
    /// when stdin is redirected (scripts/tests), where masking is impossible.</summary>
    public static string ReadSecret(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? string.Empty;

        var sb = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return sb.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                    Console.Write("\b \b");
                }
                continue;
            }
            if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar))
            {
                sb.Append(key.KeyChar);
                Console.Write('*');
            }
        }
    }

    public static string Prompt(string label, string? defaultValue = null)
    {
        Console.Write(defaultValue is null ? $"{label}: " : $"{label} [{defaultValue}]: ");
        var line = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(line) ? defaultValue ?? string.Empty : line;
    }

    public static bool Confirm(string question)
    {
        Console.Write($"{question} [y/N]: ");
        var line = Console.ReadLine()?.Trim();
        return string.Equals(line, "y", StringComparison.OrdinalIgnoreCase)
            || string.Equals(line, "yes", StringComparison.OrdinalIgnoreCase);
    }
}
