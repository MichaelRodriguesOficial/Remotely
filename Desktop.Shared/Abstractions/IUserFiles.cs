using System.Diagnostics;

namespace Monitaris.Desktop.Shared.Abstractions;

/// <summary>
/// Arquivos do usuário logado para o chat. No acesso pelo painel o app roda como SYSTEM: escolher
/// arquivos e abrir pastas acontece como o usuário (nunca uma janela de arquivos com poder de SYSTEM).
/// </summary>
public interface IUserFiles
{
    /// <summary>Janela "Abrir" do usuário. Vazio quando ele cancela.</summary>
    Task<IReadOnlyList<string>> PickFiles(string title = "Anexar no chat");

    /// <summary>Salva na pasta Downloads do usuário e devolve o caminho.</summary>
    string? SaveToDownloads(string fileName, byte[] data);

    /// <summary>Mostra o arquivo selecionado no Explorador (ou gerenciador de arquivos).</summary>
    void ShowInFolder(string path);

    /// <summary>Abre o arquivo com o programa padrão, como o usuário.</summary>
    void Open(string path);
}

/// <summary>Linux e modo sem SYSTEM: o app já roda como o usuário.</summary>
public class DefaultUserFiles : IUserFiles
{
    public async Task<IReadOnlyList<string>> PickFiles(string title = "Anexar no chat")
    {
        if (OperatingSystem.IsWindows())
        {
            return [];
        }

        // GNOME e a maioria das distribuições têm o zenity; KDE tem o kdialog. Sem nenhum dos dois,
        // avisa (antes o clipe não fazia nada e o usuário ficava sem saber por quê).
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var safeTitle = title.Replace("\"", "");
        var pickers = new (string File, string[] Args, char Separator)[]
        {
            ("zenity", ["--file-selection", "--multiple", "--separator=|", $"--title={safeTitle}"], '|'),
            ("kdialog", ["--getopenfilename", home, "--multiple", "--separate-output", "--title", safeTitle], '\n'),
        };

        foreach (var picker in pickers)
        {
            try
            {
                var info = new ProcessStartInfo(picker.File)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                foreach (var arg in picker.Args)
                {
                    info.ArgumentList.Add(arg);
                }
                using var process = Process.Start(info);
                if (process is null)
                {
                    continue;
                }
                var output = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                return output.Trim().Split(picker.Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(File.Exists)
                    .ToList();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Programa não instalado: tenta o próximo.
            }
            catch
            {
                return [];
            }
        }

        throw new PlatformNotSupportedException(
            "Não há janela de escolher arquivos neste computador (instale o zenity). Você pode arrastar o arquivo para a janela do chat.");
    }

    public string? SaveToDownloads(string fileName, byte[] data)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(folder);
        var path = Services.ReceivedFiles.GetAvailablePath(folder, Services.ReceivedFiles.SafeFileName(fileName));
        File.WriteAllBytes(path, data);
        return path;
    }

    public void ShowInFolder(string path) => Start(Path.GetDirectoryName(path) ?? path);

    public void Open(string path) => Start(path);

    private static void Start(string target)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{target}\"") { UseShellExecute = false });
                return;
            }
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // Sem programa associado.
        }
    }
}
