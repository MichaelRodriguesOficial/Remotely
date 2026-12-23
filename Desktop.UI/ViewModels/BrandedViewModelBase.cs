using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Monitaris.Desktop.Shared.Reactive;
using Microsoft.Extensions.Logging;
using Monitaris.Shared.Entities;
using System.Reflection;
using Monitaris.Desktop.Shared.Services;

namespace Monitaris.Desktop.UI.ViewModels;

public interface IBrandedViewModelBase
{
    Bitmap? Icon { get; set; }
    string ProductName { get; set; }
    WindowIcon? WindowIcon { get; set; }
}

public class BrandedViewModelBase : ObservableObject, IBrandedViewModelBase
{
    private static BrandingInfo? _brandingInfo;
    protected readonly ILogger<BrandedViewModelBase> _logger;
    protected readonly IUiDispatcher _dispatcher;
    private readonly IBrandingProvider _brandingProvider;


    public BrandedViewModelBase(
        IBrandingProvider brandingProvider,
        IUiDispatcher dispatcher,
        ILogger<BrandedViewModelBase> logger)
    {
        _brandingProvider = brandingProvider;
        _dispatcher = dispatcher;
        _logger = logger;

        ApplyBrandingImpl();
    }

    /// <summary>Personalização da organização (textos e cor do pedido de acesso e do painel).</summary>
    protected static BrandingInfo? CurrentBranding => _brandingInfo;

    public Bitmap? Icon
    {
        get => Get<Bitmap?>();
        set => Set(value);
    }

    public string ProductName
    {
        get => Get<string?>() ?? "Suporte remoto";
        set => Set(value ?? "Suporte remoto");
    }

    public WindowIcon? WindowIcon
    {
        get => Get<WindowIcon?>();
        set => Set(value);
    }

    private void ApplyBrandingImpl()
    {
        _dispatcher.Invoke(() =>
        {
            try
            {
                _brandingInfo ??= _brandingProvider.CurrentBranding;

                ProductName = _brandingInfo.Product;

                if (_brandingInfo.Icon is { Length: > 0 })
                {
                    using var imageStream = new MemoryStream(_brandingInfo.Icon);
                    Icon = new Bitmap(imageStream);
                }
                else
                {
                    using var imageStream =
                        Assembly
                            .GetExecutingAssembly()
                            .GetManifestResourceStream("Monitaris.Desktop.Shared.Assets.DefaultIcon.png") ?? new MemoryStream();

                    Icon = new Bitmap(imageStream);
                }

                WindowIcon = new WindowIcon(Icon);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error applying branding.");
            }
        });
    }
}
