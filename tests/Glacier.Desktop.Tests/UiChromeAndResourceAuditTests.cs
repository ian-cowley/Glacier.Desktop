namespace Glacier.Desktop.Tests;

using System;
using System.IO;
using System.Text;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Xunit;

public sealed class UiChromeAndResourceAuditTests
{
    private static readonly string[] ForbiddenPlaceholders =
    [
        "TO" + "DO",
        "TB" + "D",
        "Place" + "holder",
        "???"
    ];

    private static readonly string[] MojibakeMarkers =
    [
        "\uFFFD",
        "\u00C3\u00A9",
        "\u00C3\u00A2",
        "\u00E2\u20AC\u201D",
        "\u00E2\u20AC\u201C",
        "\u00E2\u20AC\u0153",
        "\u00C2\u00A0"
    ];

    [Fact]
    public void DesktopSourceAndSampleFiles_ContainZeroPlaceholdersAndZeroMojibake()
    {
        string repoRoot = FindRepoRoot();
        string desktopRoot = Path.Combine(repoRoot, "Glacier.Desktop");

        int filesScanned = 0;
        foreach (string subDir in new[] { "src", "samples" })
        {
            string fullDir = Path.Combine(desktopRoot, subDir);
            if (!Directory.Exists(fullDir)) continue;

            foreach (string file in Directory.EnumerateFiles(fullDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                filesScanned++;
                string content = File.ReadAllText(file, Encoding.UTF8);

                foreach (string marker in ForbiddenPlaceholders)
                {
                    Assert.DoesNotContain(marker, content, StringComparison.Ordinal);
                }

                foreach (string mojibake in MojibakeMarkers)
                {
                    Assert.DoesNotContain(mojibake, content, StringComparison.Ordinal);
                }
            }
        }

        Assert.True(filesScanned > 10, $"Expected >10 Desktop source files, scanned {filesScanned}.");
    }

    [Fact]
    public void DesktopDefaultChromeControls_HaveCleanStringsAndRenderWithoutEmptyFrame()
    {
        var opts = new WindowOptions();
        AssertCleanText(opts.Title);

        var statusBar = new StatusBar();
        AssertCleanText(statusBar.Status);

        var menuBar = new MenuBar();
        var fileMenu = menuBar.AddMenu("File");
        var exportItem = fileMenu.Add("Export CSV", null, "Ctrl+E");
        var btn = new DesktopButton("Apply Filter");
        var label = new TextBlock("Glacier Desktop Ready");

        AssertCleanText(fileMenu.Header);
        AssertCleanText(exportItem.Header);
        AssertCleanText(exportItem.Shortcut!);
        AssertCleanText(btn.Text);
        AssertCleanText(label.Text);

        var root = new DockPanel();
        root.Add(menuBar, DockPosition.Top);
        root.Add(statusBar, DockPosition.Bottom);
        root.Add(new FlexRow(8f) { btn, label }, DockPosition.Fill);

        using var renderer = new HeadlessWindowRenderer(640, 400);
        renderer.BeginFrame();
        renderer.RenderTree(root, 640f, 400f);
        renderer.EndFrame();

        byte[] png = renderer.EncodeToPng();
        Assert.True(png.Length > 100);
    }

    private static void AssertCleanText(string value)
    {
        Assert.False(string.IsNullOrWhiteSpace(value));
        foreach (string marker in ForbiddenPlaceholders)
        {
            Assert.DoesNotContain(marker, value, StringComparison.Ordinal);
        }
        foreach (string mojibake in MojibakeMarkers)
        {
            Assert.DoesNotContain(mojibake, value, StringComparison.Ordinal);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Glacier.Desktop")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing Glacier.Desktop.");
    }
}
