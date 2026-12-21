using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Ganss.Xss;
using Markdig;

namespace ModernBlog.Core.Markdown;

public interface IMarkdownRenderer
{
    /// <summary>Renders Markdown to HTML that is safe to embed in a page (sanitised with an allow-list).</summary>
    string Render(string markdown);
}

public sealed partial class MarkdownRenderer : IMarkdownRenderer
{
    // Form controls are never produced by Markdown (except task-list checkboxes, handled separately)
    // and would let a post present a phishing form.
    private static readonly string[] BlockedTags =
        ["form", "button", "select", "optgroup", "option", "textarea", "fieldset", "datalist", "output"];

    private const string AnchorPrefix = "md-";

    private readonly MarkdownPipeline _pipeline =
        new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .Build();

    public string Render(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        var html = Markdig.Markdown.ToHtml(markdown, _pipeline);

        return CreateSanitizer().Sanitize(html);
    }

    // A sanitizer instance is mutable and not documented as thread-safe, so build one per call.
    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();

        sanitizer.AllowedTags.ExceptWith(BlockedTags);
        sanitizer.AllowedSchemes.Add("mailto");

        // Markdig only emits text-align (table columns); anything else enables UI overlays.
        sanitizer.AllowedCssProperties.Clear();
        sanitizer.AllowedCssProperties.Add("text-align");

        // "name" enables DOM clobbering and Markdown never emits it.
        sanitizer.AllowedAttributes.Remove("name");

        // "class" and "id" are needed for code-block language hints, heading anchors and footnotes;
        // their values are restricted and namespaced in PostProcess.
        sanitizer.AllowedAttributes.Add("class");
        sanitizer.AllowedAttributes.Add("id");

        sanitizer.PostProcessNode += (_, e) => PostProcess(e.Node);

        return sanitizer;
    }

    private static void PostProcess(INode node)
    {
        if (node is not IElement element)
        {
            return;
        }

        // Task lists render as disabled checkboxes; any other <input> is removed.
        if (element.LocalName == "input")
        {
            if (string.Equals(element.GetAttribute("type"), "checkbox", StringComparison.OrdinalIgnoreCase))
            {
                element.SetAttribute("disabled", "disabled");
            }
            else
            {
                element.Remove();
            }

            return;
        }

        NamespaceAnchors(element);

        var classes = element.GetAttribute("class");
        if (classes is null)
        {
            return;
        }

        var allowed = classes
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(c => AllowedClassPattern().IsMatch(c))
            .ToArray();

        if (allowed.Length == 0)
        {
            element.RemoveAttribute("class");
        }
        else
        {
            element.SetAttribute("class", string.Join(' ', allowed));
        }
    }

    // Heading and footnote anchors. Every id is forced into the "md-" namespace so authored HTML can never
    // define an id that collides with the host page (DOM clobbering, e.g. <a id="config"> shadowing window.config),
    // and in-page links are rewritten to match.
    private static void NamespaceAnchors(IElement element)
    {
        var id = element.GetAttribute("id");
        if (id is not null)
        {
            if (AnchorNamePattern().IsMatch(id))
            {
                element.SetAttribute("id", AnchorPrefix + id);
            }
            else
            {
                element.RemoveAttribute("id");
            }
        }

        var href = element.GetAttribute("href");
        if (element.LocalName == "a" && href is { Length: > 1 } && href[0] == '#')
        {
            var fragment = SafeUnescape(href[1..]);
            if (fragment is not null && AnchorNamePattern().IsMatch(fragment))
            {
                element.SetAttribute("href", "#" + AnchorPrefix + fragment);
            }
            else
            {
                element.RemoveAttribute("href");
            }
        }
    }

    private static string? SafeUnescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    // Letters, digits and a few separators: what Markdig's auto-identifiers and footnotes produce.
    [GeneratedRegex(@"^[\p{L}\p{N}_:.-]{1,100}$")]
    private static partial Regex AnchorNamePattern();

    // Classes Markdig itself generates: code-block language hints, footnotes and task lists.
    [GeneratedRegex(@"^(language-[A-Za-z0-9_+#.-]+|footnotes|footnote-ref|footnote-back-ref|task-list-item|contains-task-list)$")]
    private static partial Regex AllowedClassPattern();
}