using System.Text;

using AlRajhiParser;

Console.OutputEncoding = Encoding.UTF8;

var exitCode = 0;

if (args.Length > 0)
{
    if (args.Length == 1 && IsHelpCommand(args[0])) Usage.Print();
    else exitCode = await RunAsync(args);
}
else
{
    // Double-clicked without arguments (or from a shortcut) the tool explains itself.
    Usage.Print();
}

// Commands are read in an endless loop, including the one that came from the command line, so the
// window never closes between statements and the next one can be dropped in straight away.
Console.Error.WriteLine("Type a command and press Enter, e.g. '--to-excel statement.pdf' or '--to-db-all 3'.");
Console.Error.WriteLine("'help' repeats this message and 'exit' closes the window.");
Console.Error.WriteLine();

while (true)
{
    var line = PromptForCommand();
    if (line is null || IsExitCommand(line)) break;
    if (line.Length == 0) continue;

    if (IsHelpCommand(line))
    {
        Usage.Print();
        continue;
    }

    exitCode = await RunAsync(SplitPaths(line));
    Console.Error.WriteLine();
}

return exitCode;

// One command line: the database commands read what an earlier run stored, every other command parses
// statements. Both are handed the raw arguments and do their own reading of them.
static Task<int> RunAsync(string[] commandArgs)
    => commandArgs.Length > 0 && DatabaseCommands.Handles(commandArgs[0])
        ? DatabaseCommands.RunAsync(commandArgs)
        : ParseCommand.RunAsync(commandArgs);

static string? PromptForCommand()
{
    Console.Error.Write("> ");
    return Console.ReadLine()?.Trim();
}

static bool IsExitCommand(string line)
    => line.Equals("exit", StringComparison.OrdinalIgnoreCase)
       || line.Equals("quit", StringComparison.OrdinalIgnoreCase)
       || line.Equals("q", StringComparison.OrdinalIgnoreCase);

static bool IsHelpCommand(string line)
    => line.Equals("help", StringComparison.OrdinalIgnoreCase)
       || line.Equals("?", StringComparison.OrdinalIgnoreCase)
       || line.Equals("-h", StringComparison.OrdinalIgnoreCase)
       || line.Equals("--help", StringComparison.OrdinalIgnoreCase);

// Windows drag & drop pastes one quoted path per file, separated by spaces.
static string[] SplitPaths(string input)
{
    var paths = new List<string>();
    var current = new StringBuilder();
    var quoted = false;

    foreach (var character in input)
    {
        if (character == '"')
        {
            quoted = !quoted;
            continue;
        }

        if (!quoted && char.IsWhiteSpace(character))
        {
            Flush();
            continue;
        }

        current.Append(character);
    }

    Flush();
    return [.. paths];

    void Flush()
    {
        if (current.Length == 0) return;
        paths.Add(current.ToString());
        current.Clear();
    }
}
