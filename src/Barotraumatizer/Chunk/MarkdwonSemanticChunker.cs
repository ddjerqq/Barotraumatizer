using System.Text.RegularExpressions;

namespace Barotraumatizer.Chunk;

public static partial class MarkdownSemanticChunker
{
    public static List<string> Chunk(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var title = lines.FirstOrDefault(l => l.StartsWith("# ")) ?? "";

        var sections = HeadingSplitRegex().Split(markdown.Replace("\r\n", "\n"));
        List<string> chunks = [];
        var currentH2 = "";

        foreach (var raw in sections)
        {
            var section = raw.Trim();
            if (!section.StartsWith("##")) continue;

            var firstLine = section.Split('\n', 2)[0];
            if (firstLine.StartsWith("## "))
            {
                currentH2 = firstLine;
                if (firstLine.Equals("## See Also", StringComparison.OrdinalIgnoreCase)) continue;
                // Skip empty ## wrapper if it immediately starts with ###
                if (section == firstLine) continue;
                chunks.Add($"{title}\n{section}".Trim());
            }
            else if (firstLine.StartsWith("### "))
            {
                chunks.Add($"{title}\n{currentH2}\n{section}".Trim());
            }
        }

        return chunks;
    }

    [GeneratedRegex(@"(?=^#{2,3} )", RegexOptions.Multiline)]
    private static partial Regex HeadingSplitRegex();
}