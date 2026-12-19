using Caliburn.Light;

namespace Caliburn.Light.Core.Tests;

public partial class GeneratedBindableObject : BindableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string? _firstName;

    [ObservableProperty]
    private int _age;

    public string? FullName => FirstName;
}

public partial class GeneratedSetPropertyOverride : BindableObject
{
    [ObservableProperty]
    private string? _name;

    public bool SetPropertyWasCalled { get; private set; }

    protected override bool SetProperty<T>(ref T field, T newValue, string? propertyName = null)
    {
        SetPropertyWasCalled = true;
        return base.SetProperty(ref field, newValue, propertyName);
    }
}

public class ObservablePropertyTests
{
    [Test]
    public async Task GeneratedProperty_NewValue_RaisesPrimaryAndDependentNotificationsInOrder()
    {
        var viewModel = new GeneratedBindableObject();
        var events = new List<string>();
        viewModel.PropertyChanging += (_, args) => events.Add("Changing:" + args.PropertyName);
        viewModel.PropertyChanged += (_, args) => events.Add("Changed:" + args.PropertyName);

        viewModel.FirstName = "Ada";

        await Assert.That(viewModel.FirstName).IsEqualTo("Ada");
        await Assert.That(events.Count).IsEqualTo(3);
        await Assert.That(events[0]).IsEqualTo("Changing:FirstName");
        await Assert.That(events[1]).IsEqualTo("Changed:FirstName");
        await Assert.That(events[2]).IsEqualTo("Changed:FullName");
    }

    [Test]
    public async Task GeneratedProperty_SameValue_DoesNotRaiseNotifications()
    {
        var viewModel = new GeneratedBindableObject { FirstName = "Ada" };
        var notifications = 0;
        viewModel.PropertyChanging += (_, _) => notifications++;
        viewModel.PropertyChanged += (_, _) => notifications++;

        viewModel.FirstName = "Ada";

        await Assert.That(notifications).IsEqualTo(0);
    }

    [Test]
    public async Task GeneratedProperty_UsesVirtualSetPropertyOverride()
    {
        var viewModel = new GeneratedSetPropertyOverride();

        viewModel.Name = "Ada";

        await Assert.That(viewModel.SetPropertyWasCalled).IsTrue();
        await Assert.That(viewModel.Name).IsEqualTo("Ada");
    }

    [Test]
    public async Task GeneratedProperty_ValueType_StoresValue()
    {
        var viewModel = new GeneratedBindableObject();

        viewModel.Age = 42;

        await Assert.That(viewModel.Age).IsEqualTo(42);
    }
}
