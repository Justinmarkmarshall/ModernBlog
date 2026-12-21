using ModernBlog.Core.Markdown;

namespace ModernBlog.UnitTests;

public class MarkdownRendererTests
{
    private readonly MarkdownRenderer _renderer = new();

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("<svg onload=alert(1)>")]
    [InlineData("[click](javascript:alert(1))")]
    [InlineData("[click](JaVaScRiPt:alert(1))")]
    [InlineData("[click](data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==)")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>")]
    [InlineData("<iframe src=\"https://evil.example\"></iframe>")]
    [InlineData("<style>body{display:none}</style>")]
    [InlineData("<form action=\"https://evil.example\"><input name=x></form>")]
    [InlineData("<div onclick=\"alert(1)\">x</div>")]
    [InlineData("![x](javascript:alert(1))")]
    [InlineData("<object data=\"https://evil.example\"></object>")]
    public void Render_StripsStoredXssVectors(string markdown)
    {
        var html = _renderer.Render(markdown).ToLowerInvariant();

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<iframe", html);
        Assert.DoesNotContain("<style", html);
        Assert.DoesNotContain("<form", html);
        Assert.DoesNotContain("<object", html);
        Assert.DoesNotContain("onerror", html);
        Assert.DoesNotContain("onload", html);
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("data:", html);
    }

    [Fact]
    public void Render_KeepsOrdinaryMarkdownFormatting()
    {
        const string markdown = """
            # Title

            Some **bold** and *italic* text with a [link](https://example.com) and <a@example.com>.

            ```csharp
            var x = 1;
            ```

            | A | B |
            |---|---|
            | 1 | 2 |

            - one
            - two
            """;

        var html = _renderer.Render(markdown);

        Assert.Contains("<h1", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<em>italic</em>", html);
        Assert.Contains("href=\"https://example.com\"", html);
        Assert.Contains("href=\"mailto:a@example.com\"", html);
        Assert.Contains("<code class=\"language-csharp\">", html);
        Assert.Contains("<table", html);
        Assert.Contains("<li>one</li>", html);
    }

    [Fact]
    public void Render_RemovesFormControlsAndNonCheckboxInputs()
    {
        var html = _renderer.Render("<form action=\"https://evil.example\"><input type=\"password\" name=\"p\"><button>Sign in</button></form>");

        Assert.DoesNotContain("<form", html);
        Assert.DoesNotContain("<input", html);
        Assert.DoesNotContain("<button", html);
        Assert.DoesNotContain("evil.example", html);
    }

    [Fact]
    public void Render_RestrictsStyleToTextAlign_AndDropsName()
    {
        var html = _renderer.Render("<div style=\"position:fixed;top:0;left:0;width:100%;height:100%\" name=\"x\">overlay</div>");

        Assert.DoesNotContain("position", html);
        Assert.DoesNotContain("style=", html);
        Assert.DoesNotContain("name=", html);
        Assert.Contains("overlay", html);
    }

    [Fact]
    public void Render_OnlyKeepsClassesGeneratedByMarkdown()
    {
        var html = _renderer.Render("<p class=\"btn btn-danger language-x\">x</p>");

        Assert.Contains("class=\"language-x\"", html);
        Assert.DoesNotContain("btn", html);
    }

    [Fact]
    public void Render_KeepsTaskListsAsDisabledCheckboxes()
    {
        var html = _renderer.Render("- [ ] todo\n- [x] done");

        Assert.Equal(2, html.Split("<input").Length - 1);
        Assert.Equal(2, html.Split("disabled=\"disabled\"").Length - 1);
        Assert.Contains("type=\"checkbox\"", html);
    }

    [Fact]
    public void Render_KeepsTableAlignment() =>
        Assert.Contains("style=\"text-align: center\"", _renderer.Render("| A |\n|:-:|\n| 1 |"));

    [Fact]
    public void Render_KeepsHeadingAnchors_InTheMdNamespace()
    {
        var html = _renderer.Render("# Hello World\n\n[Jump](#hello-world)");

        Assert.Contains("<h1 id=\"md-hello-world\">", html);
        Assert.Contains("href=\"#md-hello-world\"", html);
    }

    [Fact]
    public void Render_KeepsFootnoteLinksWorking()
    {
        var html = _renderer.Render("Text[^1]\n\n[^1]: The note");

        Assert.Contains("id=\"md-fn:1\"", html);
        Assert.Contains("id=\"md-fnref:1\"", html);
        Assert.Contains("href=\"#md-fn:1\"", html);
        Assert.Contains("href=\"#md-fnref:1\"", html);
    }

    [Fact]
    public void Render_DecodesPercentEncodedInPageLinks()
    {
        var html = _renderer.Render("# Café\n\n[go](#caf%C3%A9)");

        Assert.Contains("id=\"md-cafe\"", html); // Markdig folds accents in generated heading ids
        Assert.Contains("href=\"#md-café\"", html);
    }

    [Theory]
    [InlineData("<a id=\"config\">x</a>")]
    [InlineData("<img id=\"body\" src=\"https://example.com/a.png\">")]
    [InlineData("<div id=\"__proto__\">x</div>")]
    [InlineData("<h1 id=\"a b\">x</h1>")]
    [InlineData("<h1 id=\"x\" onclick=\"alert(1)\">x</h1>")]
    [InlineData("<p id=\"x&quot; onmouseover=&quot;alert(1)\">x</p>")]
    public void Render_NeverEmitsAnIdOutsideTheNamespace(string markdown)
    {
        var html = _renderer.Render(markdown);

        // Every id attribute value must start with the namespace, so authored HTML cannot clobber host-page ids.
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "\\sid=\"([^\"]*)\""))
        {
            Assert.StartsWith("md-", m.Groups[1].Value);
        }

        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("onmouseover", html);
        Assert.DoesNotContain(" name=", html);
    }

    [Theory]
    [InlineData("[x](#a<b)")]
    [InlineData("<a href=\"#x y\">x</a>")]
    [InlineData("<a href=\"#%E0%A4%A\">x</a>")]
    public void Render_DropsMalformedInPageLinks(string markdown) =>
        Assert.DoesNotContain("href=", _renderer.Render(markdown));

    [Fact]
    public void Render_StillBlocksScriptsOnElementsThatCarryAnchors()
    {
        var html = _renderer.Render("<a id=\"x\" href=\"javascript:alert(1)\" onclick=\"alert(1)\">x</a>").ToLowerInvariant();

        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("onclick", html);
    }

    [Fact]
    public void Render_ThrowsOnNull() =>
        Assert.Throws<ArgumentNullException>(() => _renderer.Render(null!));
}
