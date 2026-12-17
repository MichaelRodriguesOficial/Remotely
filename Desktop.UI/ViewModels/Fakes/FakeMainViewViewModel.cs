using Remotely.Desktop.Shared.Abstractions;
using Remotely.Desktop.Shared.Reactive;
using Remotely.Desktop.Shared.Services;
using Remotely.Desktop.Shared.ViewModels;
using Remotely.Shared.Models;
using Remotely.Shared.Models.Dtos;
using System.Collections.ObjectModel;
using System.Windows.Input;

namespace Remotely.Desktop.UI.ViewModels.Fakes;
public class FakeMainViewViewModel : FakeBrandedViewModelBase, IMainViewViewModel
{
    public Avalonia.Media.IBrush AccentBrush => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#4F46E5"));
    public Avalonia.Media.IBrush AccentSoftBrush => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#224F46E5"));
    public bool CanStartSessionAfterInstall => true;
    public AsyncRelayCommand CopyCodeCommand => new(() => Task.CompletedTask);
    public AsyncRelayCommand CopyInstallCommandCommand => new(() => Task.CompletedTask);
    public AsyncRelayCommand CopyLinkCommand => new(() => Task.CompletedTask);
    public string CopyFeedback { get; set; } = string.Empty;
    public string ConnectionStatus { get; set; } = "Pronto. Passe este código ao técnico.";
    public bool HasInstallCommand => false;
    public bool HasViewers => true;
    public ObservableCollection<Remotely.Desktop.Shared.Abstractions.PresenceEntry> PanelViewers { get; } = new();
    public bool HasPanelViewers => false;
    public string Host => "https://suporte.empresa.com.br";
    public string InstallCommandText { get; set; } = string.Empty;
    public AsyncRelayCommand InstallAgentCommand => new(() => Task.CompletedTask);
    public string InstallMessage { get; set; } = string.Empty;
    public bool InstallSucceeded { get; set; }
    public bool IsAgentInstalled => false;
    public bool IsChoiceVisible => State == MainViewState.Choice;
    public bool IsConnected { get; set; } = true;
    public bool IsInstallResultVisible => State == MainViewState.InstallResult;
    public bool IsInstallingVisible => State == MainViewState.Installing;
    public bool IsLoadingVisible => State == MainViewState.Loading;
    public bool IsNoServerVisible => State == MainViewState.NoServer;
    public bool IsSessionVisible => State == MainViewState.Session;
    public AsyncRelayCommand RemoveViewersCommand => new(() => Task.CompletedTask);
    public AsyncRelayCommand RunOnlyCommand => new(() => Task.CompletedTask);
    public IList<IViewer> SelectedViewers { get; } = new List<IViewer>();
    public string ServerName => "suporte.empresa.com.br";
    public string SessionCode { get; set; } = "392 527 094";
    public ICommand ShowChoiceCommand => new RelayCommand(() => { });
    public MainViewState State { get; set; } = MainViewState.Session;
    public ObservableCollection<IViewer> Viewers { get; } = new() { new FakeViewer() };

    public Task Init() => Task.CompletedTask;

    private class FakeViewer : IViewer
    {
        public IScreenCapturer Capturer => null!;

        public double CurrentFps => default;

        public double CurrentMbps => default;

        public bool DisconnectRequested { get; set; } = false;

        public bool Superseded { get; set; }
        public bool HasControl { get; set; } = true;

        public int ImageQuality => 80;

        public string VideoCodec { get; set; } = Remotely.Shared.Models.Dtos.VideoCodecs.Jpeg;

        public bool KeyFrameRequested { get; set; }

        public bool IsResponsive => true;

        public string Name { get; set; } = "Rick James";

        public TimeSpan RoundTripLatency => default;

        public string ViewerConnectionId { get; set; } = string.Empty;

        public void AppendSentFrame(SentFrame sentFrame)
        {
        }

        public Task ApplyAutoQuality()
        {
            return Task.CompletedTask;
        }

        public Task SendDto<T>(T dto, Remotely.Shared.Models.Dtos.DtoType type)
        {
            return Task.CompletedTask;
        }

        public Task CalculateMetrics()
        {
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }

        public void IncrementFpsCount()
        {
            
        }

        public Task SendAudioSample(byte[] audioSample)
        {
            return Task.CompletedTask;
        }

        public Task SendClipboardText(string clipboardText)
        {
            return Task.CompletedTask;
        }

        public Task SendCursorChange(CursorInfo cursorInfo)
        {
            return Task.CompletedTask;
        }

        public Task SendDesktopStream(IAsyncEnumerable<byte[]> asyncEnumerable, Guid streamId)
        {
            return Task.CompletedTask;
        }

        public Task<bool> TrySendFrameDirect(byte[] frame)
        {
            return Task.FromResult(false);
        }


        public Task SendFile(FileUpload fileUpload, Action<double> progressUpdateCallback, CancellationToken cancelToken)
        {
            return Task.CompletedTask;
        }

        public Task SendScreenData(string selectedDisplay, IEnumerable<string> displayNames, int screenWidth, int screenHeight)
        {
            return Task.CompletedTask;
        }

        public Task SendScreenSize(int width, int height)
        {
            return Task.CompletedTask;
        }

        public Task SendSessionMetrics(SessionMetricsDto metrics)
        {
            return Task.CompletedTask;
        }

        public Task SendWindowsSessions()
        {
            return Task.CompletedTask;
        }

        public void SetLastFrameReceived(DateTimeOffset timestamp)
        {
        }

        public Task<bool> WaitForViewer()
        {
            return Task.FromResult(true);
        }
    }
}
