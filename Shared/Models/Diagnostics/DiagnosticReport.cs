using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Monitaris.Shared.Models.Diagnostics;

/// <summary>Testes disponíveis na aba Diagnóstico.</summary>
public static class DiagnosticTests
{
    public const string Health = "health";
    public const string Disks = "disks";
    public const string Battery = "battery";
    public const string Devices = "devices";
    public const string Network = "network";
    public const string System = "system";
    public const string DiskSpeed = "disk-speed";
    public const string CpuStress = "cpu-stress";
    public const string MemoryTest = "memory-test";
    public const string Startup = "startup";
    public const string Software = "software";
    public const string Drivers = "drivers";

    /// <param name="ShortName">Nome curto para cabeçalhos de tabela.</param>
    /// <param name="Icon">Classes do ícone Font Awesome.</param>
    public sealed record TestInfo(string Id, string Name, string ShortName, string Icon, string Description, bool Heavy, bool RequiresRestart = false, bool WindowsOnly = false, bool Slow = false);

    public static IReadOnlyList<TestInfo> All { get; } =
    [
        new(Health, "Nota de saúde", "Nota", "fa-solid fa-heart-pulse", "Confere o computador em 10 etapas (discos, telas azuis, proteção, atualizações, programas, inicialização, lixo, memória, reinício) e dá uma nota de 0 a 100, com o que corrigir.", false, WindowsOnly: true),
        new(Disks, "Saúde dos discos", "Discos", "fa-solid fa-hard-drive", "SMART lido direto do disco (NVMe e SATA): veredito Bom/Atenção/Ruim, setores ruins, vida útil, temperatura e espaço livre.", false),
        new(Battery, "Bateria", "Bateria", "fa-solid fa-battery-three-quarters", "Capacidade real x de fábrica, ciclos, ritmo de desgaste e autonomia estimada, com veredito.", false),
        new(Devices, "Dispositivos com erro", "Dispositivos", "fa-solid fa-microchip", "Drivers com problema, telas azuis, desligamentos inesperados e erros críticos recentes.", false),
        new(Network, "Rede", "Rede", "fa-solid fa-wifi", "Ping do gateway, DNS, internet e servidor, perda de pacotes, latência e sinal do Wi-Fi.", false),
        new(System, "Sistema", "Sistema", "fa-solid fa-shield-halved", "Reinício pendente, tempo ligado, atualizações, antivírus, BitLocker e último teste de memória.", false),
        new(DiskSpeed, "Velocidade do disco", "Vel. do disco", "fa-solid fa-gauge-high", "Grava e lê um arquivo temporário (até 1 GB) e mede MB/s. Cerca de 30 segundos.", true),
        new(CpuStress, "Estresse de CPU", "Estresse de CPU", "fa-solid fa-temperature-high", "CPU a 100% por 60 segundos, medindo frequência e temperatura (superaquecimento).", true),
        new(MemoryTest, "Teste de memória", "Teste de memória", "fa-solid fa-memory", "Agenda o Diagnóstico de Memória do Windows e reinicia o computador em 2 minutos.", true, RequiresRestart: true),
        new(Startup, "Inicialização", "Inicialização", "fa-solid fa-rocket", "Programas que abrem com o Windows (de todos os usuários logados): ligar, desligar e tirar os que apontam para programas que não existem mais.", false, WindowsOnly: true),
        new(Software, "Programas desatualizados", "Programas", "fa-solid fa-box-open", "Programas com versão nova pelo winget, com atualização de um por um ou de todos.", false, WindowsOnly: true, Slow: true),
        new(Drivers, "Drivers no Windows Update", "Drivers", "fa-solid fa-microchip", "Drivers com versão nova no Windows Update, com instalação de todos.", false, WindowsOnly: true, Slow: true),
    ];

    public static TestInfo? Get(string id) => All.FirstOrDefault(x => x.Id == id);

    /// <summary>
    /// Os rápidos do dia a dia (botão "Rápidos", diagnóstico agendado): sem os pesados e sem os que
    /// consultam winget e Windows Update, que podem levar minutos.
    /// </summary>
    public static IEnumerable<TestInfo> Quick => All.Where(x => !x.Heavy && !x.Slow);
}

public enum DiagnosticStatus
{
    Pending = 0,
    Running = 1,
    Ok = 2,
    Warning = 3,
    Error = 4,
    Skipped = 5,
    Info = 6,

    /// <summary>Cancelado pelo painel.</summary>
    Canceled = 7
}

/// <summary>Resultado de uma execução de diagnóstico (vários testes).</summary>
public class DiagnosticReport
{
    public string RunId { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>Quando o servidor recebeu a última notícia do agente (o painel avisa se demora).</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    public bool Completed { get; set; }
    public List<DiagnosticTestResult> Tests { get; set; } = [];

    public DiagnosticStatus OverallStatus =>
        Tests.Count == 0 ? DiagnosticStatus.Pending :
        Tests.Any(x => x.Status == DiagnosticStatus.Error) ? DiagnosticStatus.Error :
        Tests.Any(x => x.Status == DiagnosticStatus.Warning) ? DiagnosticStatus.Warning :
        Tests.Any(x => x.Status is DiagnosticStatus.Pending or DiagnosticStatus.Running) ? DiagnosticStatus.Running :
        DiagnosticStatus.Ok;
}

public class DiagnosticTestResult
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DiagnosticStatus Status { get; set; }

    /// <summary>Uma frase com a conclusão ("2 discos saudáveis", "Perda de 20% no Wi-Fi").</summary>
    public string? Summary { get; set; }

    /// <summary>Nota de 0 a 100 (só na Nota de saúde).</summary>
    public int? Score { get; set; }

    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public List<DiagnosticItem> Items { get; set; } = [];
}

/// <summary>Uma linha do resultado: o que foi verificado, o valor e se está bom.</summary>
public class DiagnosticItem
{
    /// <summary>Agrupador opcional (ex.: nome do disco).</summary>
    public string? Group { get; set; }

    public string Label { get; set; } = string.Empty;
    public string? Value { get; set; }
    public DiagnosticStatus Status { get; set; } = DiagnosticStatus.Info;

    /// <summary>Explicação ou recomendação quando há alerta.</summary>
    public string? Hint { get; set; }

    /// <summary>Reparo sugerido para este item (ID de <see cref="DiagnosticRepairs"/>).</summary>
    public string? Repair { get; set; }

    /// <summary>Alvo do reparo (letra da unidade, ID do dispositivo...).</summary>
    public string? RepairTarget { get; set; }
}

/// <summary>JSON compactado (gzip) para trafegar relatórios grandes pelo SignalR.</summary>
public static class DiagnosticSerializer
{
    public const int MaxJsonBytes = 4 * 1024 * 1024;

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string ToJson(DiagnosticReport report) => JsonSerializer.Serialize(report, JsonOptions);

    public static DiagnosticReport? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<DiagnosticReport>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static byte[] Compress(DiagnosticReport report)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(report, JsonOptions);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(json, 0, json.Length);
        }
        return output.ToArray();
    }

    public static bool TryDecompress(byte[]? data, out DiagnosticReport? report)
    {
        report = null;
        if (data is null || data.Length == 0)
        {
            return false;
        }

        try
        {
            using var input = new MemoryStream(data);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > MaxJsonBytes)
                {
                    return false;
                }
                output.Write(buffer, 0, read);
            }

            report = JsonSerializer.Deserialize<DiagnosticReport>(output.ToArray(), JsonOptions);
            return report is not null && !string.IsNullOrWhiteSpace(report.RunId);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
        {
            return false;
        }
    }
}
