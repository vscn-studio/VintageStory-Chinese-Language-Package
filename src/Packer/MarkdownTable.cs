namespace Packer;

internal static class MarkdownTable
{
    public static string FormatLinkedName(string name, string url)
    {
        var label = EscapeMarkdownTableCell(name).Replace("[", "\\[").Replace("]", "\\]");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var link) || link.Scheme is not ("http" or "https"))
            return label;
        var destination = link.AbsoluteUri.Replace("(", "%28").Replace(")", "%29").Replace("|", "%7C");
        return $"[{label}]({destination})";
    }

    public static string EscapeMarkdownTableCell(string value) =>
        value.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ").Trim();
}
