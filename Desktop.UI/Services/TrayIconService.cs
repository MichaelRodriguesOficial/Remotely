using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Shared.Services;
using System.Diagnostics;
using System.Threading;

namespace Monitaris.Desktop.UI.Services;

/// <summary>
/// Ícone ao lado do relógio, como o de outros programas de suporte: mostra o nome do produto e do
/// computador; clicar (ou "Abrir") abre a janela de suporte assistido. Um por usuário.
/// </summary>
public interface ITrayIconService
{
    Task Start();
}

internal class TrayIconService(
    IUiDispatcher dispatcher,
    IBrandingProvider brandingProvider,
    IAppState appState,
    ILogger<TrayIconService> logger) : ITrayIconService
{
    // Guardado enquanto o processo vive: é o que impede um segundo ícone na mesma sessão.
    private static Mutex? _instanceMutex;
    private TrayIcon? _trayIcon;

    public async Task Start()
    {
        _instanceMutex = new Mutex(true, @"Local\MonitarisTrayIcon", out var created);
        if (!created)
        {
            logger.LogInformation("Tray icon already running in this session.");
            dispatcher.Shutdown();
            return;
        }

        var branding = brandingProvider.CurrentBranding;
        var product = string.IsNullOrWhiteSpace(branding.Product) ? "Suporte remoto" : branding.Product;

        await dispatcher.InvokeAsync(() =>
        {
            var app = dispatcher.CurrentApp;
            if (app is null)
            {
                return;
            }

            WindowIcon? icon = null;
            if (branding.Icon is { Length: > 0 })
            {
                using var stream = new MemoryStream(branding.Icon);
                icon = new WindowIcon(stream);
            }

            var open = new NativeMenuItem($"Abrir {product}");
            open.Click += (_, _) => OpenSupportWindow();
            var computer = new NativeMenuItem($"Computador: {Environment.MachineName}") { IsEnabled = false };

            var menu = new NativeMenu();
            menu.Items.Add(open);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(computer);

            _trayIcon = new TrayIcon
            {
                Icon = icon,
                ToolTipText = $"{product} · {Environment.MachineName}",
                Menu = menu,
                IsVisible = true
            };
            _trayIcon.Clicked += (_, _) => OpenSupportWindow();

            TrayIcon.SetIcons(app, [_trayIcon]);
        });

        logger.LogInformation("Tray icon started.");
    }

    /// <summary>A mesma janela do atalho da área de trabalho (suporte assistido, com código de acesso).</summary>
    private void OpenSupportWindow()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
            {
                return;
            }
            var args = $"--mode Attended --host \"{appState.Host}\"";
            if (!string.IsNullOrWhiteSpace(appState.OrganizationId))
            {
                args += $" --org-id {appState.OrganizationId}";
            }
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error while opening the support window from the tray.");
        }
    }
}
