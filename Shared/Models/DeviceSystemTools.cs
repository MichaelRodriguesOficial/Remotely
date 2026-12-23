using System;
using System.Collections.Generic;

namespace Monitaris.Shared.Models;

/// <summary>Um processo em execução no computador (aba Processos).</summary>
public class DeviceProcessInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Conta dona do processo (ex.: "EMPRESA\maria", "SYSTEM", "root").</summary>
    public string? UserName { get; set; }

    /// <summary>Uso de CPU medido durante a leitura, em % do computador inteiro (0 a 100).</summary>
    public double CpuPercent { get; set; }

    /// <summary>Memória em uso (working set), em bytes.</summary>
    public long MemoryBytes { get; set; }

    public string? Path { get; set; }
    public DateTimeOffset? StartTime { get; set; }

    /// <summary>Sessão do Windows (0 = serviços). Sempre 0 fora do Windows.</summary>
    public int SessionId { get; set; }

    /// <summary>Processo que o agente se recusa a encerrar (sistema ou o próprio agente).</summary>
    public bool Protected { get; set; }
}

public class DeviceProcessList
{
    public List<DeviceProcessInfo> Processes { get; set; } = [];
    public int ProcessorCount { get; set; }
    public long TotalMemoryBytes { get; set; }
    public string? Error { get; set; }
}

/// <summary>Um serviço do Windows ou unidade do systemd (aba Serviços).</summary>
public class DeviceServiceInfo
{
    /// <summary>Nome interno (Windows: nome do serviço; Linux: unidade, ex. "ssh.service").</summary>
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Um de <see cref="Monitaris.Shared.Protocol.ServiceStates"/>.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>Um de <see cref="Monitaris.Shared.Protocol.ServiceStartupTypes"/>.</summary>
    public string StartupType { get; set; } = string.Empty;

    /// <summary>Conta com que o serviço roda (Windows).</summary>
    public string? Account { get; set; }
    public string? Path { get; set; }
    public bool CanStop { get; set; }

    /// <summary>Serviço que o agente se recusa a parar ou desativar (o próprio agente).</summary>
    public bool Protected { get; set; }
}

public class DeviceServiceList
{
    public List<DeviceServiceInfo> Services { get; set; } = [];

    /// <summary>Tipos de início que este sistema aceita (Linux não tem "Manual" nem "Atraso").</summary>
    public List<string> SupportedStartupTypes { get; set; } = [];
    public string? Error { get; set; }
}

/// <summary>Resposta de uma ação no computador (encerrar processo, iniciar serviço...).</summary>
public class DeviceCommandResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;

    public static DeviceCommandResult Ok(string message) => new() { Success = true, Message = message };
    public static DeviceCommandResult Fail(string message) => new() { Success = false, Message = message };
}
