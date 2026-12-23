namespace Monitaris.Desktop.UI.ViewModels.Fakes;
internal class FakeSessionIndicatorWindowViewModel : FakeBrandedViewModelBase, ISessionIndicatorWindowViewModel
{
    public string TechnicianName => "Michael Rodrigues";
    public string Initials => "MR";
    public string StatusText => "Controlando este computador";
    public string ElapsedText => "Conectado há 12 min";
    public string SupportContact => "Dúvidas: ramal 2020";
    public bool HasSupportContact => true;
    public bool IsExpanded => true;
    public bool IsCollapsed => false;
    public bool IsConfirming => false;
    public bool IsEnding => false;
    public System.Windows.Input.ICommand EndSessionCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public System.Windows.Input.ICommand ConfirmEndCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public System.Windows.Input.ICommand CancelEndCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public System.Windows.Input.ICommand HideCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public System.Windows.Input.ICommand ShowCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public System.Windows.Input.ICommand OpenChatCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public System.Windows.Input.ICommand ToggleChatCommand { get; } = new Monitaris.Desktop.Shared.Reactive.RelayCommand(() => { });
    public bool IsChatOpen => false;
    public string? ChatPreview => "Michael Rodrigues: Pode me mandar um print do erro?";
    public bool HasChatPreview => true;
    public int UnreadChats => 2;
    public bool HasUnreadChats => true;
    public string UnreadText => "2";

    public Task PromptForExit()
    {
        return Task.CompletedTask;
    }
}
