using Monitaris.Desktop.Shared.Services;
using Monitaris.Desktop.Shared.ViewModels;

namespace Monitaris.Desktop.Shared.Abstractions;

public interface IFileTransferService
{
    string GetBaseDirectory();

    /// <summary>
    /// Recebe um arquivo do visualizador. <paramref name="destination"/> vem no primeiro pedaço:
    /// vazio, "drop:x;y" (pasta sob o ponto onde foi solto) ou "path:..." (pasta escolhida).
    /// </summary>
    Task ReceiveFile(Monitaris.Shared.Models.Dtos.FileDto dto, IViewer viewer);

    /// <summary>Pastas de um caminho do computador, para o visualizador escolher onde salvar.</summary>
    Monitaris.Shared.Models.Dtos.FolderListDto ListFolders(string? path, bool includeFiles = false);

    /// <summary>"Baixar arquivos" do visualizador: envia os arquivos ao técnico, com a janela de progresso na tela.</summary>
    Task SendFilesToViewer(IReadOnlyList<string> paths, IViewer viewer);
    void OpenFileTransferWindow(IViewer viewer);
    Task UploadFile(FileUpload file, IViewer viewer, Action<double> progressUpdateCallback, CancellationToken cancelToken);
}
