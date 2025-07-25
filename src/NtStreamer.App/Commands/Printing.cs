using System.Text;

namespace NtStreamer.App.Commands;

internal static class Printing
{
    public static void Define(string term, string definition, int termColumnWidth, TextWriter output)
    {
        int definitionColumnWidth = (Console.IsOutputRedirected ? 120 : Console.WindowWidth) - termColumnWidth - 1;

        if (definitionColumnWidth <= 0) return;

        string paddedTerm = term.PadRight(termColumnWidth);
        StringBuilder currentLine = new StringBuilder();

        foreach (string word in definition.Split(' '))
        {
            if (currentLine.Length > 0 && currentLine.Length + word.Length + 1 > definitionColumnWidth)
            {
                output.Write(paddedTerm);
                output.WriteLine(currentLine.ToString());
                paddedTerm = new string(' ', termColumnWidth);
                currentLine.Clear();
            }

            if (currentLine.Length > 0) currentLine.Append(' ');
            currentLine.Append(word);
        }

        if (currentLine.Length <= 0) return;
        output.Write(paddedTerm);
        output.WriteLine(currentLine.ToString());
    }
}
