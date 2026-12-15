using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Platform;

namespace SaveVault.Desktop.Tests;

/// <summary>The controller layer: presses become actions once, held directions repeat, actions move the UI.</summary>
public sealed class GamepadTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void A_press_acts_once_and_a_held_direction_repeats_like_a_key()
    {
        var mapper = new GamepadMapper();

        Assert.Equal([GamepadAction.Down, GamepadAction.Activate], mapper.Step(GamepadButtons.Down | GamepadButtons.A, Ms(0)));
        Assert.Empty(mapper.Step(GamepadButtons.Down | GamepadButtons.A, Ms(100)));
        Assert.Empty(mapper.Step(GamepadButtons.Down, Ms(399)));
        Assert.Equal([GamepadAction.Down], mapper.Step(GamepadButtons.Down, Ms(400)));
        Assert.Empty(mapper.Step(GamepadButtons.Down, Ms(480)));
        Assert.Equal([GamepadAction.Down], mapper.Step(GamepadButtons.Down, Ms(520)));
        Assert.Empty(mapper.Step(GamepadButtons.None, Ms(600)));
        Assert.Equal([GamepadAction.NextPage], mapper.Step(GamepadButtons.RightShoulder, Ms(700)));
        Assert.Equal([GamepadAction.Back, GamepadAction.Backup, GamepadAction.Search],
            mapper.Step(GamepadButtons.RightShoulder | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y, Ms(720)));
    }

    [Fact]
    public void A_stick_past_half_way_counts_as_the_d_pad()
    {
        Assert.Equal(GamepadButtons.None, Gamepads.Stick(1000, -1000));
        Assert.Equal(GamepadButtons.Up | GamepadButtons.Right, Gamepads.Stick(30000, -30000));
        Assert.Equal(GamepadButtons.Down | GamepadButtons.Left, Gamepads.Stick(short.MinValue, short.MaxValue));
    }

    [AvaloniaFact]
    public async Task Controller_actions_move_through_the_library_and_the_pages()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        var library = model.Library!;
        await Ui.Until(() => library.HasScanned && library.Selected is not null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GameList").ContainerFromIndex(0)!.Focus();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var first = library.Selected!.Title;

        GamepadInput.Perform(window, GamepadAction.Down);
        await Ui.Until(() => library.Selected?.Title != first);
        Assert.Equal("Moss and Marrow", library.Selected!.Title);

        GamepadInput.Perform(window, GamepadAction.NextPage);
        Assert.True(model.IsStorage);
        GamepadInput.Perform(window, GamepadAction.PreviousPage);
        GamepadInput.Perform(window, GamepadAction.PreviousPage);
        Assert.True(model.IsSettings);
        window.Close();
    }
}
