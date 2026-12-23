using Avalonia.Controls;
using Monitaris.Desktop.Shared.Reactive;
using Microsoft.Extensions.Logging;
using System.Windows.Input;
using Monitaris.Desktop.Shared.Services;


namespace Monitaris.Desktop.UI.ViewModels;

public interface IPromptForAccessWindowViewModel : IBrandedViewModelBase
{
    string OrganizationName { get; set; }
    bool PromptResult { get; set; }
    string RequesterName { get; set; }
    string RequestMessage { get; }
    string PromptTitle { get; }
    string AllowText { get; }
    string DenyText { get; }
    string SupportContact { get; }
    bool HasSupportContact { get; }
    Avalonia.Media.IBrush AccentBrush { get; }
    Avalonia.Media.IBrush AccentSoftBrush { get; }
    string CountdownText { get; }
    bool HasCountdown { get; }
    ICommand SetResultNo { get; }
    ICommand SetResultYes { get; }
}

public class PromptForAccessWindowViewModel : BrandedViewModelBase, IPromptForAccessWindowViewModel
{
    public PromptForAccessWindowViewModel(
        string requesterName,
        string organizationName,
        IBrandingProvider brandingProvider,
        IUiDispatcher dispatcher,
        ILogger<BrandedViewModelBase> logger,
        int autoAcceptSeconds = 0)
        : base(brandingProvider, dispatcher, logger)
    {
        _remaining = autoAcceptSeconds;
        if (autoAcceptSeconds > 0)
        {
            _timer = new System.Threading.Timer(_ => _dispatcher.Post(Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        if (!string.IsNullOrWhiteSpace(requesterName))
        {
            RequesterName = requesterName;
        }

        if (!string.IsNullOrWhiteSpace(organizationName))
        {
            OrganizationName = organizationName;
        }
    }

    public string OrganizationName
    {
        get => Get<string>() ?? "suporte de TI";
        set
        {
            Set(value);
            NotifyPropertyChanged(nameof(RequestMessage));
        }

    }

    public bool PromptResult { get; set; }

    public string RequesterName
    {
        get => Get<string>() ?? "um técnico";
        set
        {
            Set(value);
            NotifyPropertyChanged(nameof(RequestMessage));
        }
    }

    private readonly System.Threading.Timer? _timer;
    private int _remaining;

    public bool HasCountdown => _timer is not null;

    public string CountdownText => _remaining > 0
        ? $"Sem resposta, o acesso será permitido em {_remaining} s."
        : "Permitindo o acesso...";

    private void Tick()
    {
        if (_remaining > 0)
        {
            _remaining--;
        }
        if (_remaining <= 0)
        {
            _timer?.Dispose();
        }
        NotifyPropertyChanged(nameof(CountdownText));
    }

    public string RequestMessage =>
        Monitaris.Shared.Models.BrandingTexts.PromptMessage(CurrentBranding, RequesterName, OrganizationName, Environment.MachineName);

    public string PromptTitle => Monitaris.Shared.Models.BrandingTexts.PromptTitle(CurrentBranding);

    public string AllowText => Monitaris.Shared.Models.BrandingTexts.AllowText(CurrentBranding);

    public string DenyText => Monitaris.Shared.Models.BrandingTexts.DenyText(CurrentBranding);

    public string SupportContact => CurrentBranding?.SupportContact?.Trim() ?? string.Empty;

    public bool HasSupportContact => !string.IsNullOrWhiteSpace(SupportContact);

    public Avalonia.Media.IBrush AccentBrush =>
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(Monitaris.Shared.Models.BrandingTexts.AccentColor(CurrentBranding)));

    public Avalonia.Media.IBrush AccentSoftBrush
    {
        get
        {
            var color = Avalonia.Media.Color.Parse(Monitaris.Shared.Models.BrandingTexts.AccentColor(CurrentBranding));
            return new Avalonia.Media.SolidColorBrush(new Avalonia.Media.Color(0x26, color.R, color.G, color.B));
        }
    }
    public ICommand SetResultNo => new RelayCommand<Window>(window =>
    {
        PromptResult = false;
        if (window is not null)
        {
            window.Close();
        }
    });

    public ICommand SetResultYes => new RelayCommand<Window>(window =>
    {
        PromptResult = true;
        if (window is not null)
        {
            window.Close();
        }
    });
}
