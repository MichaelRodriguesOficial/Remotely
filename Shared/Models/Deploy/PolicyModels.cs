using System;
using System.Collections.Generic;
using System.Linq;

namespace Monitaris.Shared.Models.Deploy;

/// <summary>Um item da política: um pacote (instalar ou desinstalar) ou um script da biblioteca.</summary>
public class PolicyItem
{
    /// <summary><see cref="DeployJobKinds"/> (pacote ou script).</summary>
    public string Kind { get; set; } = DeployJobKinds.Package;

    /// <summary>ID do pacote ou do script.</summary>
    public string SourceId { get; set; } = string.Empty;

    /// <summary><see cref="DeployOperations"/> (só pacotes).</summary>
    public string Operation { get; set; } = DeployOperations.Install;

    /// <summary>Nome quando foi adicionado (para mostrar mesmo se o item sumir da biblioteca).</summary>
    public string Name { get; set; } = string.Empty;
}

public static class PolicyRules
{
    public const int MaxItems = 30;
    public const int MaxGroups = 50;

    public static readonly (int Hours, string Label)[] ReapplyOptions =
    [
        (6, "A cada 6 horas"),
        (12, "A cada 12 horas"),
        (24, "Todo dia"),
        (72, "A cada 3 dias"),
        (168, "Toda semana"),
    ];

    public static string ReapplyLabel(int hours) =>
        ReapplyOptions.FirstOrDefault(x => x.Hours == hours).Label ?? $"A cada {hours} horas";

    /// <summary>Confere a política antes de salvar. Lista vazia = ok.</summary>
    public static List<string> Validate(string? name, IReadOnlyCollection<string> groupIds, IReadOnlyCollection<PolicyItem> items, int reapplyHours, string? windowStart, string? windowEnd)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add("Dê um nome à política.");
        }
        if (groupIds.Count == 0)
        {
            errors.Add("Escolha ao menos um grupo.");
        }
        if (groupIds.Count > MaxGroups)
        {
            errors.Add($"No máximo {MaxGroups} grupos por política.");
        }
        if (items.Count == 0)
        {
            errors.Add("Adicione ao menos um item (pacote ou script).");
        }
        if (items.Count > MaxItems)
        {
            errors.Add($"No máximo {MaxItems} itens por política.");
        }
        if (items.Any(x => x.Kind is not (DeployJobKinds.Package or DeployJobKinds.Script) || string.IsNullOrWhiteSpace(x.SourceId)))
        {
            errors.Add("Há um item inválido.");
        }
        if (items.Any(x => x.Kind == DeployJobKinds.Package && !DeployOperations.All.Contains(x.Operation)))
        {
            errors.Add("Escolha instalar ou desinstalar em cada pacote.");
        }
        var duplicates = items.GroupBy(x => (x.Kind, x.SourceId, x.Operation)).Where(x => x.Count() > 1).ToList();
        if (duplicates.Count > 0)
        {
            errors.Add($"\"{duplicates[0].First().Name}\" aparece duas vezes.");
        }
        if (items.Where(x => x.Kind == DeployJobKinds.Package).GroupBy(x => x.SourceId).Any(x => x.Select(i => i.Operation).Distinct().Count() > 1))
        {
            errors.Add("O mesmo pacote não pode ser instalado e desinstalado na mesma política.");
        }
        if (reapplyHours is < 1 or > 24 * 30)
        {
            errors.Add("Reaplicação entre 1 hora e 30 dias.");
        }
        var hasStart = !string.IsNullOrWhiteSpace(windowStart);
        var hasEnd = !string.IsNullOrWhiteSpace(windowEnd);
        if (hasStart != hasEnd || (hasStart && (!DeployRules.TryParseTime(windowStart, out _) || !DeployRules.TryParseTime(windowEnd, out _))))
        {
            errors.Add("Janela de horário inválida (preencha início e fim no formato HH:mm).");
        }
        return errors;
    }

    /// <summary>Nome da implantação criada para o item.</summary>
    public static string JobName(string policyName, PolicyItem item) =>
        item.Kind == DeployJobKinds.Script
            ? $"Política {policyName}: {item.Name}"
            : $"Política {policyName}: {DeployOperations.Label(item.Operation)} {item.Name}";
}
