using Remotely.Desktop.Shared.Reactive;
using System.Windows.Input;

namespace Remotely.Desktop.UI.ViewModels.Fakes;

public class FakePromptForAccessViewModel : FakeBrandedViewModelBase, IPromptForAccessWindowViewModel
{
    public string OrganizationName { get; set; } = "Test Organization";
    public bool PromptResult { get; set; }
    public string RequesterName { get; set; } = "Test Requester";



    public ICommand CloseCommand => new RelayCommand(() => { });

    public ICommand MinimizeCommand => new RelayCommand(() => { });

    public string RequestMessage => "Test request message";

    public string PromptTitle => Remotely.Shared.Models.BrandingTexts.DefaultPromptTitle;

    public string AllowText => Remotely.Shared.Models.BrandingTexts.DefaultAllowText;

    public string DenyText => Remotely.Shared.Models.BrandingTexts.DefaultDenyText;

    public string SupportContact => "Dúvidas: ramal 2020";

    public bool HasSupportContact => true;

    public Avalonia.Media.IBrush AccentBrush => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#4F46E5"));

    public Avalonia.Media.IBrush AccentSoftBrush => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#264F46E5"));

    public string CountdownText => "Sem resposta, o acesso será permitido em 30 s.";

    public bool HasCountdown => true;

    public ICommand SetResultNo => new RelayCommand(() => { });

    public ICommand SetResultYes => new RelayCommand(() => { });
}
