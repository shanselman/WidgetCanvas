using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using WidgetCore;

namespace WidgetHost;

public partial class App : Application
{
    private Window? window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log(e.Exception);
    }

    private static void Log(Exception error)
    {
        var message = error is Microsoft.UI.Xaml.Markup.XamlParseException ? error.Message : "";
        File.WriteAllText(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "last-error.txt"),
            $"{error.GetType().Name} (0x{error.HResult:X8})\n{message}\n{error.StackTrace}");
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try { await Launch(); }
        catch (Exception error) { Log(error); throw; }
    }

    private async Task Launch()
    {
        var command = Environment.GetCommandLineArgs();
        if (command is [_, "--preview", var file])
        {
            var shelf = new Shelf();
            var recipe = Recipe.Parse(File.ReadAllText(file));
            shelf.Apply(recipe);
            var preview = new DesktopWindow(null, shelf.Show(recipe.Id), shelf);
            window = preview;
            preview.Activate();
            return;
        }

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var instance = AppInstance.FindOrRegisterForKey("WidgetShelf");
        if (!instance.IsCurrent)
        {
            await instance.RedirectActivationToAsync(activation);
            Exit();
            return;
        }

        var library = new MainWindow();
        window = library;
        var queue = library.DispatcherQueue;
        instance.Activated += (_, args) => queue.TryEnqueue(() => library.HandleActivation(args));
        library.HandleActivation(activation);
    }
}
