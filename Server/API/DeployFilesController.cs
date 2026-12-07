using Microsoft.AspNetCore.Mvc;
using Remotely.Server.Auth;
using Remotely.Server.Services.Deploy;

namespace Remotely.Server.API;

/// <summary>Instaladores dos pacotes, baixados pelos agentes (com retomada).</summary>
// Uso interno (agente, cliente de suporte): fora da documentação da API.
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/deploy/files")]
[ApiController]
[ServiceFilter(typeof(ExpiringTokenFilter))]
public class DeployFilesController(IDeployService _deployService) : ControllerBase
{
    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id)
    {
        var file = await _deployService.GetFileForDownload(id);
        if (file is null)
        {
            return NotFound();
        }

        // Login ou chave de API: só arquivos da própria organização. Token (agente): o servidor
        // só entrega o token junto com o pacote.
        if (HttpContext.TryGetOrganizationId(out var organizationId) && organizationId != file.Value.File.OrganizationID)
        {
            return NotFound();
        }

        return PhysicalFile(file.Value.Path, "application/octet-stream", file.Value.File.FileName, enableRangeProcessing: true);
    }
}
