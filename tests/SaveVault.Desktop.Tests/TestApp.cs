using Avalonia;
using Avalonia.Headless;

using SaveVault.Desktop;
using SaveVault.Desktop.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace SaveVault.Desktop.Tests;

/// <summary>The real App (styles, tokens, templates) on the headless platform, drawn with Skia for screenshots.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
