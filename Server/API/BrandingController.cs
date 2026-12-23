using Monitaris.Shared.Extensions;
using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.API;

// Uso interno (agente, cliente de suporte): fora da documentação da API.
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/[controller]")]
[ApiController]
public class BrandingController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly ILogger<BrandingController> _logger;

    public BrandingController(
        IDataService dataService,
        ILogger<BrandingController> logger)
    {
        _dataService = dataService;
        _logger = logger;
    }


    [HttpGet("{organizationId}")]
    public async Task<ActionResult<BrandingInfo>> Get(string organizationId)
    {
        var result = await _dataService.GetBrandingInfo(organizationId);
        _logger.LogResult(result);
        if (!result.IsSuccess)
        {
            return NotFound();
        }
        return result.Value;
    }

    /// <summary>Logotipo do painel (o ícone da Personalização, quando ligado). Público: aparece na tela de entrada.</summary>
    [HttpGet("logo")]
    [HttpGet("{organizationId}/logo")]
    [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> GetLogo(string? organizationId = null)
    {
        if (string.IsNullOrWhiteSpace(organizationId))
        {
            var orgResult = await _dataService.GetDefaultOrganization();
            if (!orgResult.IsSuccess)
            {
                return NotFound();
            }
            organizationId = orgResult.Value.ID;
        }

        var brandingResult = await _dataService.GetBrandingInfo(organizationId);
        if (!brandingResult.IsSuccess || !Monitaris.Shared.Models.BrandingTexts.HasPanelLogo(brandingResult.Value))
        {
            return NotFound();
        }
        return File(brandingResult.Value.Icon, "image/png");
    }

    [HttpGet]
    public async Task<BrandingInfo> GetDefault()
    {
        var orgResult = await _dataService.GetDefaultOrganization();
        _logger.LogResult(orgResult);

        if (!orgResult.IsSuccess)
        {
            return new();
        }

        var brandingResult = await _dataService.GetBrandingInfo(orgResult.Value.ID);
        _logger.LogResult(brandingResult);

        if (!orgResult.IsSuccess || 
            brandingResult.Value is null)
        {
            return new();
        }

        return brandingResult.Value;
    }
}
