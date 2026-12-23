namespace Monitaris.Server.Services.Email;

/// <summary>Variável que o modelo aceita, escrita como {{nome}}.</summary>
/// <param name="IsHtml">Já vem em HTML pronto (tabela do relatório). As outras são sempre codificadas.</param>
public sealed record EmailTemplateVariable(string Name, string Description, string Sample, bool IsHtml = false);

/// <summary>Um tipo de e-mail que o servidor manda, com o texto padrão (Servidor › Modelos de e-mail).</summary>
/// <param name="Secrets">Variáveis com link de acesso ou código: saem no e-mail, mas são tiradas do registro da fila.</param>
public sealed record EmailTemplateDefinition(
    string Key,
    string Name,
    string Description,
    string Icon,
    string DefaultSubject,
    string DefaultBody,
    IReadOnlyList<EmailTemplateVariable> Variables,
    IReadOnlyList<string>? Secrets = null);

/// <summary>Assunto e corpo editados pelo administrador. Vazio = usa o padrão.</summary>
public class EmailTemplateOverride
{
    public string? Subject { get; set; }
    public string? Body { get; set; }
}

/// <summary>Moldura aplicada a todos os e-mails: cabeçalho com logo e nome, cor de destaque e rodapé.</summary>
public class EmailLayoutSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Mostra o ícone da Personalização no cabeçalho.</summary>
    public bool ShowLogo { get; set; } = true;

    /// <summary>Cor do cabeçalho (#RRGGBB). Vazio = cor da Personalização.</summary>
    public string? AccentColor { get; set; }

    /// <summary>Texto do cabeçalho. Vazio = nome da Personalização (ou da organização).</summary>
    public string? HeaderText { get; set; }

    public string FooterText { get; set; } = DefaultFooter;

    public const string DefaultFooter = "Mensagem automática de {{empresa}}. Não é preciso responder.";
}

public static class EmailTemplateCatalog
{
    public const string Test = "teste";
    public const string AccountCreated = "conta-criada";
    public const string Invite = "convite";
    public const string ConfirmAccount = "confirmar-conta";
    public const string PasswordResetLink = "senha-link";
    public const string PasswordResetCode = "senha-codigo";
    public const string RemoteSession = "acesso-remoto";
    public const string Monitoring = "monitoramento";
    public const string ScriptError = "script-erro";
    public const string Report = "relatorio";
    public const string SupportRequest = "pedido-suporte";

    /// <summary>Valem em todos os modelos.</summary>
    public static IReadOnlyList<EmailTemplateVariable> CommonVariables { get; } =
    [
        new("empresa", "Nome da Personalização (ou da organização)", "CAV SUL"),
        new("painel", "Endereço do painel", "https://suporte.exemplo.com.br"),
        new("data", "Data e hora do envio", "14/12/2026 09:45"),
    ];

    private static EmailTemplateVariable Link(string description) => new("link", description, "https://suporte.exemplo.com.br/...");

    public static IReadOnlyList<EmailTemplateDefinition> All { get; } =
    [
        new(Test, "E-mail de teste", "Botão \"Salvar e enviar e-mail de teste\" da configuração de e-mail.", "fa-solid fa-vial",
            "{{empresa}}: e-mail de teste",
            "<p>Olá, {{nome}}!</p>\n<p>Tudo certo: o servidor consegue enviar e-mails.</p>",
            [new("nome", "Nome de quem pediu o teste", "Michael")]),

        new(AccountCreated, "Conta criada", "Quando um administrador cria um usuário e marca \"enviar e-mail\".", "fa-solid fa-user-plus",
            "Sua conta em {{empresa}}",
            "<p>Olá, {{nome}}!</p>\n<p>Uma conta foi criada para você em <strong>{{empresa}}</strong>.</p>\n<p>Seu login é <strong>{{login}}</strong>.</p>\n<p><a class=\"botao\" href=\"{{link}}\">Criar minha senha</a></p>",
            [new("nome", "Primeiro nome da pessoa", "Ana"), new("login", "E-mail de login", "ana@exemplo.com.br"), Link("Link para criar a senha")],
            ["link"]),

        new(Invite, "Convite", "Convite para entrar na organização.", "fa-solid fa-envelope-open",
            "Convite para {{empresa}}",
            "<p>Olá!</p>\n<p>Você foi convidado para a organização <strong>{{empresa}}</strong>.</p>\n<p>Entre com a sua conta e aceite pelo botão abaixo. Ao aceitar, você sai da organização atual. O convite vale {{validade}}.</p>\n<p><a class=\"botao\" href=\"{{link}}\">Aceitar convite</a></p>",
            [Link("Link do convite"), new("validade", "Por quanto tempo o convite vale", "7 dias")],
            ["link"]),

        new(ConfirmAccount, "Confirmar conta", "Confirmação do e-mail ao criar a conta ou trocar o e-mail.", "fa-solid fa-circle-check",
            "Confirme seu e-mail",
            "<p>Para confirmar seu e-mail, use o botão abaixo.</p>\n<p><a class=\"botao\" href=\"{{link}}\">Confirmar e-mail</a></p>\n<p class=\"discreto\">Se não foi você, ignore este e-mail.</p>",
            [Link("Link de confirmação")],
            ["link"]),

        new(PasswordResetLink, "Redefinir senha", "\"Esqueci a senha\" na tela de entrada.", "fa-solid fa-key",
            "Redefinir a senha",
            "<p>Foi pedida a redefinição da senha da sua conta.</p>\n<p><a class=\"botao\" href=\"{{link}}\">Criar senha nova</a></p>\n<p class=\"discreto\">Se não foi você, ignore este e-mail. Sua senha continua a mesma.</p>",
            [Link("Link para criar a senha nova")],
            ["link"]),

        new(PasswordResetCode, "Código de senha", "Código para redefinir a senha (pela API).", "fa-solid fa-hashtag",
            "Código para redefinir a senha",
            "<p>Foi pedido um código para redefinir a senha da sua conta.</p>\n<p class=\"destaque\">{{codigo}}</p>\n<p class=\"discreto\">Se não foi você, ignore este e-mail.</p>",
            [new("codigo", "Código de redefinição", "839201")],
            ["codigo"]),

        new(RemoteSession, "Acesso remoto aberto", "Aviso de sessão de controle remoto (Configuração › Acesso remoto › Avisar por e-mail).", "fa-solid fa-display",
            "Acesso remoto: {{computador}} ({{grupo}})",
            "<p><strong>{{tecnico}}</strong> abriu uma sessão de controle remoto em <strong>{{computador}}</strong>.</p>\n<table class=\"dados\">\n<tr><td>Grupo</td><td>{{grupo}}</td></tr>\n<tr><td>Login</td><td>{{login}}</td></tr>\n<tr><td>Modo</td><td>{{modo}}</td></tr>\n<tr><td>IP do técnico</td><td>{{ip}}</td></tr>\n<tr><td>Início</td><td>{{inicio}}</td></tr>\n</table>\n<p class=\"discreto\">O histórico completo fica em Sessões remotas.</p>",
            [new("tecnico", "Nome do técnico", "Michael Rodrigues"), new("computador", "Nome do computador", "BRA3IT002"),
             new("grupo", "Grupo do computador", "TI"), new("login", "Login do técnico", "michael@exemplo.com.br"),
             new("modo", "Controle ou só visualizar", "controle"), new("ip", "IP do técnico", "10.0.0.15"),
             new("inicio", "Data e hora do início", "14/12/2026 09:30")]),

        new(Monitoring, "Monitoramento", "Avisos das regras de monitoramento (abriu, continua, resolveu, teste).", "fa-solid fa-heart-pulse",
            "{{titulo}}",
            "<p><span class=\"selo\" style=\"background:{{cor}}\">{{situacao}}</span></p>\n<p style=\"font-size:16px\"><strong>{{tipo}}</strong> em <strong>{{computador}}</strong></p>\n<p>{{mensagem}}</p>\n<table class=\"dados\">\n<tr><td>Regra</td><td>{{regra}} ({{regra_detalhe}})</td></tr>\n<tr><td>Grupo</td><td>{{grupo}}</td></tr>\n<tr><td>Início</td><td>{{inicio}}</td></tr>\n<tr><td>Duração</td><td>{{duracao}}</td></tr>\n</table>\n<p><a class=\"botao\" href=\"{{link}}\">Abrir o computador</a></p>",
            [new("titulo", "Título pronto (situação, tipo e computador)", "[Crítico] Disco quase cheio em BRA3IT002"),
             new("situacao", "Crítico, Atenção, Resolvido, Ainda acontecendo ou Aviso de teste", "Crítico"),
             new("cor", "Cor da situação (#RRGGBB)", "#dc2626"),
             new("tipo", "O que foi verificado", "Disco quase cheio"), new("computador", "Nome do computador", "BRA3IT002"),
             new("mensagem", "Detalhe do problema", "C: com 4% livre (9 GB de 237 GB)"),
             new("regra", "Nome da regra", "Disco C:"), new("regra_detalhe", "Como a regra funciona", "livre abaixo de 10%"),
             new("grupo", "Grupo do computador", "TI"), new("inicio", "Quando começou", "14/12/2026 08:10"),
             new("duracao", "Há quanto tempo", "1 h 35 min"), Link("Link do computador no painel")]),

        new(ScriptError, "Script com erro", "Script ou instalação que falhou num computador (opção \"enviar e-mail no erro\").", "fa-solid fa-terminal",
            "Script com erro: {{script}}",
            "<p>O script <strong>{{script}}</strong> deu erro em <strong>{{computador}}</strong>.</p>\n<table class=\"dados\">\n<tr><td>Computador</td><td>{{computador}} ({{computador_id}})</td></tr>\n<tr><td>Grupo</td><td>{{grupo}}</td></tr>\n</table>\n<p>{{mensagem}}</p>\n<pre>{{saida}}</pre>",
            [new("script", "Nome do script", "Limpar temporários"), new("computador", "Nome do computador", "BRA3IT002"),
             new("computador_id", "ID do computador", "b39f3ad2-f038-49ea-aac4-991a8f168aa1"), new("grupo", "Grupo do computador", "TI"),
             new("mensagem", "Resumo do erro", "Código de saída 1"), new("saida", "Saída de erro", "Acesso negado.")]),

        new(Report, "Relatório", "Relatórios agendados e enviados pela tela de relatórios (com o .csv anexo).", "fa-solid fa-table",
            "[{{empresa}}] {{relatorio}}",
            "<p>Segue o relatório <strong>{{relatorio}}</strong>. A lista completa está no arquivo anexo.</p>\n{{tabela}}",
            [new("relatorio", "Nome do relatório", "Computadores sem antivírus"),
             new("tabela", "Tabela do relatório (já em HTML)", "<table class=\"dados\"><tr><td>BRA3IT002</td><td>Sem antivírus</td></tr></table>", IsHtml: true)]),

        new(SupportRequest, "Pedido de suporte", "Formulário público \"Pedir suporte\" (vai para os usuários da organização).", "fa-solid fa-life-ring",
            "Pedido de suporte: {{nome}}",
            "<p><strong>{{nome}}</strong> pediu suporte.</p>\n<table class=\"dados\">\n<tr><td>Computador</td><td>{{computador}}</td></tr>\n<tr><td>E-mail</td><td>{{email}}</td></tr>\n<tr><td>Telefone</td><td>{{telefone}}</td></tr>\n<tr><td>Aceita chat</td><td>{{chat}}</td></tr>\n</table>",
            [new("nome", "Nome de quem pediu", "Joana Souza"), new("computador", "Computador", "BRA3IT002"),
             new("email", "E-mail informado", "joana@exemplo.com.br"), new("telefone", "Telefone informado", "(11) 99999-0000"),
             new("chat", "Aceita conversar pelo chat", "sim")]),
    ];

    public static EmailTemplateDefinition? Get(string key) =>
        All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
}
