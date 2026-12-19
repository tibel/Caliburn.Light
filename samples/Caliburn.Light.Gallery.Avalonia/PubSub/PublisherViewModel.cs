using System.Windows.Input;

namespace Caliburn.Light.Gallery.Avalonia.PubSub;

public sealed partial class PublisherViewModel : BindableObject
{
    private readonly IEventAggregator _eventAggregator;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MessageLength))]
    private string? _message;

    public int MessageLength => Message?.Length ?? 0;

    public PublisherViewModel(IEventAggregator eventAggregator)
    {
        _eventAggregator = eventAggregator;

        PublishCommand = DelegateCommandBuilder.NoParameter()
            .OnExecute(Publish)
            .OnCanExecute(() => !string.IsNullOrEmpty(Message))
            .Observe(this, nameof(Message))
            .Build();
    }

    public ICommand PublishCommand { get; }

    private void Publish()
    {
        if (Message is null)
            return;

        _eventAggregator.Publish(Message);
        Message = null;
    }
}
