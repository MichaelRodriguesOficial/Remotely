using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Extensions;
using Monitaris.Server.Services;
using Monitaris.Shared;

namespace Monitaris.Server.API;

// Uso interno (agente, cliente de suporte): fora da documentação da API.
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/[controller]")]
[ApiController]
public class FileSharingController : ControllerBase
{
    private readonly IDataService _dataService;

    public FileSharingController(IDataService dataService)
    {
        _dataService = dataService;
    }

    [HttpGet("{id}")]
    [ServiceFilter(typeof(ExpiringTokenFilter))]
    public async Task<IActionResult> Get(string id)
    {
        var sharedFileResult = await _dataService.GetSharedFiled(id);

        if (!sharedFileResult.IsSuccess)
        {
            return NotFound();
        }

        var sharedFile = sharedFileResult.Value;

        // Usuário e chave de API: só arquivos da própria organização. Agente (token): só da organização
        // dos computadores a que o token foi entregue.
        if (!await ExpiringTokenFilter.CanAccessOrganization(HttpContext, _dataService, sharedFile.OrganizationID))
        {
            return NotFound();
        }

        var contentType = sharedFile.ContentType ?? "application/octet-stream";
        return File(sharedFile.FileContents, contentType, sharedFile.FileName);
    }

    [HttpPost]
    [ServiceFilter(typeof(ExpiringTokenFilter))]
    [RequestSizeLimit(AppConstants.MaxUploadFileSize)]
    public async Task<IEnumerable<string>> Post()
    {
        if (Request.Form.Files.Count == 0)
        {
            return Array.Empty<string>();
        }

        var fileIds = new List<string>();

        // Arquivo enviado pelo agente fica na organização do computador que recebeu o token.
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            orgId = await ExpiringTokenFilter.GetTokenOrganization(HttpContext, _dataService) ?? string.Empty;
        }

        foreach (var file in Request.Form.Files)
        {
            var id = await _dataService.AddSharedFile(file, orgId);
            fileIds.Add(id);
        }
        return fileIds;
    }
}
