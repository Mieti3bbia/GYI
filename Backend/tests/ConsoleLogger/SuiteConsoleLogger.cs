using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Client;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;

namespace FYI.Tests.ConsoleOutput;

/// <summary>Renders VSTest events as a live list and a final table in the terminal.</summary>
[FriendlyName("gyi-console")]
[ExtensionUri("logger://gyi/console")]
public sealed class SuiteConsoleLogger : ITestLoggerWithParameters
{
    private readonly object outputLock = new();
    private bool interactive = !Console.IsOutputRedirected;
    private string suite = "Suite di test";

    /// <inheritdoc />
    public void Initialize(TestLoggerEvents events, Dictionary<string, string?> parameters)
    {
        // The SDK can forward the runner's output through a pipe even in a terminal.
        interactive |= parameters.TryGetValue("terminal", out var terminal) && terminal == "true";
        Initialize(events, "");
    }

    /// <inheritdoc />
    public void Initialize(TestLoggerEvents events, string testRunDirectory)
    {
        events.TestRunStart += (_, args) =>
        {
            lock (outputLock)
            {
                var assembly = Path.GetFileNameWithoutExtension(args.TestRunCriteria.Sources?.FirstOrDefault());
                suite = assembly == "integration_tests" ? "Test di integrazione" :
                    assembly == "tests" ? "Test unitari" : "Suite di test";

                // Redirected output stays readable and keeps the existing console transcript.
                if (interactive)
                {
                    Console.Write("\u001b[2J\u001b[H");
                }

                WriteLine($"  {suite.ToUpperInvariant()}", ConsoleColor.Cyan);
                Console.WriteLine("  ESITO     DURATA  CASO");
                Console.WriteLine("  " + new string('-', 64));
            }
        };
        events.TestResult += (_, args) => ShowResult(args.Result);
        events.TestRunMessage += (_, args) =>
        {
            if (args.Level == TestMessageLevel.Informational) return;
            lock (outputLock)
                WriteLine(args.Message, args.Level == TestMessageLevel.Error ? ConsoleColor.Red : ConsoleColor.Yellow);
        };
        events.TestRunComplete += (_, args) => ShowSummary(args);
    }

    private void ShowResult(TestResult result)
    {
        var (label, color) = result.Outcome switch
        {
            TestOutcome.Passed => ("OK", ConsoleColor.Green),
            TestOutcome.Failed => ("KO", ConsoleColor.Red),
            TestOutcome.Skipped => ("SALTO", ConsoleColor.Yellow),
            _ => (result.Outcome.ToString(), ConsoleColor.Gray)
        };
        lock (outputLock)
        {
            Write($"  {label,-7}", color);
            Console.Write($" {result.Duration.TotalMilliseconds,6:0} ms  ");
            // Some parameterized test names include whitespace used as validation input.
            var name = (result.DisplayName ?? result.TestCase.FullyQualifiedName)
                .ReplaceLineEndings("\\n").Replace("\t", "\\t").Replace("\0", "\\0");
            WriteLine(name, ConsoleColor.Blue);
            if (result.Outcome == TestOutcome.Failed)
            {
                WriteLine(result.ErrorMessage, ConsoleColor.Red);
                Console.WriteLine(result.ErrorStackTrace);
                foreach (var message in result.Messages)
                    Console.WriteLine(message.Text);
            }
        }
    }

    private void ShowSummary(TestRunCompleteEventArgs run)
    {
        lock (outputLock)
        {
            var stats = run.TestRunStatistics;
            Console.WriteLine();
            WriteLine($"  Riepilogo · {suite}", ConsoleColor.Cyan);
            Console.WriteLine("  +-----------------+------------+");
            Console.WriteLine("  | Voce            |     Valore |");
            Console.WriteLine("  +-----------------+------------+");
            Row("Superati", stats?[TestOutcome.Passed].ToString() ?? "-", ConsoleColor.Green);
            Row("Falliti", stats?[TestOutcome.Failed].ToString() ?? "-", ConsoleColor.Red);
            Row("Saltati", stats?[TestOutcome.Skipped].ToString() ?? "-", ConsoleColor.Yellow);
            Row("Totale eseguiti", stats?.ExecutedTests.ToString() ?? "-", ConsoleColor.Cyan);
            Row("Durata", $"{run.ElapsedTimeInRunningTests.TotalSeconds:0.00} s", ConsoleColor.Cyan);
            Console.WriteLine("  +-----------------+------------+");
            if (run.IsAborted || run.IsCanceled)
                WriteLine(run.Error?.Message ?? "  Esecuzione interrotta", ConsoleColor.Red);
        }
    }

    private void Row(string label, string value, ConsoleColor color)
    {
        Console.Write($"  | {label,-15} | ");
        Write($"{value,10}", color);
        Console.WriteLine(" |");
    }

    private void WriteLine(string? value, ConsoleColor color)
    {
        Write(value, color);
        Console.WriteLine();
    }

    private void Write(string? value, ConsoleColor color)
    {
        if (!interactive)
        {
            Console.Write(value);
            return;
        }

        var foreground = color switch
        {
            ConsoleColor.Green => 92,
            ConsoleColor.Red => 91,
            ConsoleColor.Yellow => 93,
            ConsoleColor.Blue => 94,
            ConsoleColor.Cyan => 96,
            _ => 39
        };
        Console.Write($"\u001b[{foreground}m{value}\u001b[0m");
    }
}
