using System.Threading.Tasks;
using System.Windows.Input;

namespace Caliburn.Light.Gallery.Avalonia.SimpleMDI;

public sealed partial class TabViewModel : Screen, IHaveDisplayName
{
    [ObservableProperty]
    private string? _displayName;

    public TabViewModel()
    {
        CloseCommand = DelegateCommandBuilder.NoParameter()
            .OnExecute(TryCloseAsync)
            .Build();
    }

    public ICommand CloseCommand { get; }

    public override string? ToString()
    {
        return DisplayName;
    }

    public override async Task<bool> CanCloseAsync()
    {
        await Task.Delay(500);
        return true;
    }
}
