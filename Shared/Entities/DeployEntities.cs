using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>Pacote de software: arquivos, verificações e ações de instalação e desinstalação.</summary>
public class DeployPackage
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(200)]
    public string Name { get; set; } = string.Empty;

    [StringLength(50)]
    public string? Version { get; set; }

    [StringLength(2000)]
    public string? Description { get; set; }

    /// <summary>"windows", "linux" ou "any" (<see cref="Models.Deploy.DeployPlatforms"/>).</summary>
    [StringLength(20)]
    public string Platform { get; set; } = Models.Deploy.DeployPlatforms.Windows;

    /// <summary>JSON de <see cref="Models.Deploy.DeployDefinition"/>.</summary>
    public string Definition { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [StringLength(256)]
    public string? UpdatedBy { get; set; }
}

/// <summary>Instalador enviado ao servidor para os pacotes (fica em AppData/DeployFiles).</summary>
public class DeployFile
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(260)]
    public string FileName { get; set; } = string.Empty;

    public long Size { get; set; }

    /// <summary>SHA-256 em hexadecimal minúsculo.</summary>
    [StringLength(64)]
    public string Sha256 { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }
}

/// <summary>Distribuição: um pacote (instalar ou desinstalar) enviado a computadores e grupos.</summary>
public class DeployJob
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>"package" ou "script" (<see cref="Models.Deploy.DeployJobKinds"/>).</summary>
    [StringLength(20)]
    public string Kind { get; set; } = Models.Deploy.DeployJobKinds.Package;

    /// <summary>Script da biblioteca de onde veio (implantações de script). Vazio = comando digitado na hora.</summary>
    [StringLength(64)]
    public string? SourceId { get; set; }

    /// <summary>Repetição: hourly, daily, weekly ou monthly (<see cref="Models.Deploy.DeployRepeat"/>). Vazio = uma vez.</summary>
    [StringLength(20)]
    public string? RepeatInterval { get; set; }

    /// <summary>Próxima repetição (só com <see cref="RepeatInterval"/>).</summary>
    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>Pacote de origem (vazio nas implantações de script).</summary>
    [StringLength(64)]
    public string PackageID { get; set; } = string.Empty;

    [StringLength(200)]
    public string PackageName { get; set; } = string.Empty;

    [StringLength(50)]
    public string? PackageVersion { get; set; }

    [StringLength(20)]
    public string Platform { get; set; } = Models.Deploy.DeployPlatforms.Windows;

    /// <summary>Cópia do pacote no momento da distribuição: editar o pacote não muda o que já foi enviado.</summary>
    public string Definition { get; set; } = "{}";

    /// <summary>"install" ou "uninstall".</summary>
    [StringLength(20)]
    public string Operation { get; set; } = Models.Deploy.DeployOperations.Install;

    /// <summary>JSON de <see cref="Models.Deploy.DeployTargets"/>.</summary>
    public string Targets { get; set; } = "{}";

    /// <summary>Política que criou esta implantação (vazio = criada à mão).</summary>
    [StringLength(64)]
    public string? PolicyID { get; set; }

    /// <summary>Active, Paused, Canceled, Finished (<see cref="Models.Deploy.DeployJobStatuses"/>).</summary>
    [StringLength(20)]
    public string Status { get; set; } = Models.Deploy.DeployJobStatuses.Active;

    public DateTimeOffset StartAt { get; set; }

    /// <summary>Depois disso não envia mais (computadores que não apareceram ficam "Não executado").</summary>
    public DateTimeOffset? EndAt { get; set; }

    /// <summary>Janela de horário (HH:mm, horário do servidor). Vazio = qualquer hora.</summary>
    [StringLength(5)]
    public string? WindowStart { get; set; }

    [StringLength(5)]
    public string? WindowEnd { get; set; }

    /// <summary>Tentativas por computador (1 = sem repetir).</summary>
    public int MaxAttempts { get; set; } = 3;

    public int RetryMinutes { get; set; } = 30;

    /// <summary>Se maior que zero, roda de novo nesse intervalo (as verificações pulam o que já está certo).</summary>
    public int ReapplyHours { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }
}

/// <summary>Situação da distribuição em um computador.</summary>
public class DeployJobTarget
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string JobID { get; set; } = string.Empty;

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(256)]
    public string? DeviceName { get; set; }

    /// <summary><see cref="Models.Deploy.DeployTargetStatuses"/>.</summary>
    [StringLength(20)]
    public string Status { get; set; } = Models.Deploy.DeployTargetStatuses.Pending;

    public int Attempts { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    [StringLength(500)]
    public string? Message { get; set; }

    public bool RebootRequired { get; set; }

    /// <summary>JSON com os passos da última execução (<see cref="Models.Deploy.DeployLogEntry"/>).</summary>
    public string? Log { get; set; }
}
