<p align="center">
  <img src="Assets/Monitaris_Icon.png" alt="Monitaris" width="96">
</p>

<h1 align="center">Monitaris</h1>

<p align="center">
  <b>Acesso remoto e gestão dos computadores da empresa, em português e no seu próprio servidor.</b><br>
  Controle a tela, veja o inventário, conserte problemas, instale programas e receba avisos, tudo num painel só.
</p>

<p align="center">
  <a href="https://github.com/MichaelRodriguesOficial/Monitaris/releases/latest"><img src="https://img.shields.io/github/v/release/MichaelRodriguesOficial/Monitaris?label=release&color=6366f1" alt="Última versão"></a>
  <a href="https://github.com/MichaelRodriguesOficial/Monitaris/actions/workflows/run_tests.yml"><img src="https://github.com/MichaelRodriguesOficial/Monitaris/actions/workflows/run_tests.yml/badge.svg?branch=master" alt="Testes"></a>
  <img src="https://img.shields.io/badge/.NET-10-512bd4" alt=".NET 10">
  <a href="https://hub.docker.com/r/michechel10/monitaris"><img src="https://img.shields.io/badge/docker-michechel10%2Fmonitaris-2496ED?logo=docker&logoColor=white" alt="Imagem Docker"></a>
  <img src="https://img.shields.io/badge/interface-pt__BR-informational" alt="Interface em português">
  <a href="LICENSE"><img src="https://img.shields.io/badge/licença-GPL--3.0-blue" alt="Licença GPL-3.0"></a>
  <a href="https://github.com/sponsors/MichaelRodriguesOficial"><img src="https://img.shields.io/badge/apoie-%E2%9D%A4-db61a2?logo=githubsponsors" alt="Apoie o projeto"></a>
</p>

<p align="center">
  <a href="#recursos">Recursos</a> ·
  <a href="#como-usar">Como usar</a> ·
  <a href="#instalacao">Instalação</a> ·
  <a href="#configuracao">Configuração</a> ·
  <a href="#seguranca">Segurança</a> ·
  <a href="#problemas">Solução de problemas</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="#apoie">Apoie ☕</a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset=".github/media/painel-escuro.png">
    <img src=".github/media/painel-claro.png" width="900" alt="Painel do Monitaris: computadores online, conformidade, sistemas, acessos remotos e implantações por dia">
  </picture>
  <br><sub>O Painel, primeira tela depois do login. Tem tema claro e escuro.</sub>
</p>

---

Fork mantido do [immense/Remotely](https://github.com/immense/Remotely), cujo desenvolvimento foi encerrado em dezembro de 2024.
Aqui o projeto continua, com o nome **Monitaris**, em **.NET 10**, com interface nova em português, correções de segurança e muito mais do que o acesso remoto.

<a id="recursos"></a>

## ✨ Recursos

<table>
<tr>
<td width="50%" valign="top">

### 🖥️ Controle remoto
Vídeo H.265 ou H.264 em até 60 quadros por segundo, som do computador, chat, copiar e colar texto e arquivos, atalhos do Windows,
**tela preta**, troca de usuário e **reiniciar e voltar**, também em modo de segurança.

</td>
<td width="50%" valign="top">

### 🩺 Diagnóstico e reparo
**Nota de saúde de 0 a 100**, discos, bateria, telas azuis com a causa provável, rede, programas e drivers desatualizados.
O botão **Corrigir** conserta e testa de novo, com o andamento ao vivo.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 📦 Inventário
Hardware, softwares, monitores, antivírus e patrimônio, com **busca em tudo**
(`fabricante:dell software:zoom -status:offline`), colunas à sua escolha e exportação.

</td>
<td width="50%" valign="top">

### 🚀 Deploy e políticas
Instale programas (MSI, EXE, winget, Linux), atualizações do Windows, chaves de registro e scripts em vários computadores, agora,
agendado ou como rotina. **Políticas** mantêm cada grupo no padrão.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 🔔 Monitoramento
Avisa quando um computador cai, o disco enche, um serviço para, a bateria está gasta, aparece um software proibido ou o
notebook sai da área. No painel, por **e-mail** ou **webhook** (n8n).

</td>
<td width="50%" valign="top">

### 🛡️ Conformidade
Confere BitLocker, antivírus, firewall, Windows Update, Secure Boot, TPM e UAC. Guarda as **chaves do BitLocker**
criptografadas e registra quem consultou.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 📍 Computador perdido
**Mapa** com a última posição conhecida, bloqueio, **modo perdido** com mensagem na tela e **apagar dados** à distância, com confirmação dupla.

</td>
<td width="50%" valign="top">

### 🧾 Tudo registrado
Quem acessou, quando, por quanto tempo e o que fez, com gravação por grupo, anotação enviada ao **GLPI** e **relatórios
agendados** por e-mail.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 👥 Perfis e grupos
Perfis prontos (SuperAdmin, Administrador, Suporte N1, N2 e N3, Somente leitura) ou os seus, com os grupos que cada
técnico enxerga.

</td>
<td width="50%" valign="top">

### 🎨 Com a sua cara
Nome, ícone, cores e textos do painel, do pedido de acesso, do app de suporte, do modo perdido e dos e-mails, com prévia.

</td>
</tr>
</table>

### O que muda em relação ao Remotely original

| | Remotely original | Monitaris |
|---|:---:|:---:|
| Mantido e em .NET atual | ❌ arquivado, .NET 8 | ✅ .NET 10 |
| Interface em português | — | ✅ |
| Vídeo H.265/H.264 e som em Opus | — | ✅ |
| Copiar e colar arquivos, atalhos do Windows, tela preta | — | ✅ |
| Chat com emojis, imagens e documentos, também durante o acesso | só texto, fora do acesso | ✅ |
| Aceite do usuário | só "pedir permissão" | ✅ por grupo: aceita sozinho, sempre exige ou não pergunta |
| Inventário de hardware e software com busca | — | ✅ |
| Diagnóstico com reparo em um clique | — | ✅ |
| Processos, serviços, arquivos, registro, eventos e contas à distância | — | ✅ |
| Pacotes, winget, Windows Update e políticas por grupo | só scripts | ✅ |
| Monitoramento, conformidade, mapa e relatórios agendados | — | ✅ |
| Histórico de sessões, anotação e chamado no GLPI | — | ✅ |
| Perfis de acesso por técnico | — | ✅ |
| Um computador não consegue se passar por outro | — | ✅ chave por computador |

### O que funciona em cada sistema

| | Windows | Linux (Ubuntu e Debian) | macOS |
|---|:---:|:---:|:---:|
| Agente: inventário, scripts e terminal | ✅ | ✅ | ✅ |
| Controle remoto e app de suporte | ✅ | ✅ com Xorg | — |
| Tela preta, contas, registro, winget, Windows Update e a maior parte dos reparos | ✅ | — | — |

<a id="como-usar"></a>

## 🎬 Como usar, área por área

As imagens são de um servidor de demonstração, com computadores e pessoas fictícios.

### 📊 Painel

Quantos computadores estão online, conformidade, discos cheios, implantações com erro, acessos por dia e a lista do que **precisa
de atenção**. Filtre por grupo e clique num número para abrir a lista. Atualiza sozinho a cada minuto.

### 🏠 Dispositivos

Todos os computadores em cartões, com CPU, memória e disco ao vivo. Busque por nome, usuário, série, patrimônio ou tag e clique
para abrir. Tudo do computador fica em abas: Resumo, Inventário, Diagnóstico, Eventos, Processos, Serviços, Arquivos,
Registro, Contas, Localização e Conformidade. Marque vários para usar o terminal, scripts rápidos, ações e reparos em todos.
A visão **Mapa** mostra a última posição conhecida de cada um.

<p align="center"><img src=".github/media/dispositivos.gif" width="900" alt="Dispositivos: busca, computador aberto e aba Conformidade com a nota"></p>

### 📦 Inventário

A lista de todos os computadores, como a do GLPI. A busca procura em tudo, inclusive softwares e IPs:

- **texto livre:** `chrome`, `"Windows 11"`, `PAT-001237`, `10.10.20.57`;
- **por campo:** `nome:`, `usuario:`, `local:`, `status:`, `serie:`, `tipo:`, `fabricante:`, `modelo:`, `so:`, `cpu:`,
  `patrimonio:`, `grupo:`, `tag:`, `software:`, `ip:`, `mac:`, `antivirus:`, `agente:`;
- **excluir e combinar:** `fabricante:dell software:chrome -status:offline`.

Escolha e reordene as colunas, faça ações em lote e exporte ou envie por e-mail.

<p align="center"><img src=".github/media/inventario.gif" width="900" alt="Inventário: busca por campo, colunas, exportação e softwares de um computador"></p>

### 🩺 Diagnóstico

Uma linha por computador, com a nota e o resultado de cada teste. Escolha os testes, clique em **Executar** e acompanhe um a um.
Cada item com problema tem o botão **Corrigir** (limpeza, chkdsk, SFC e DISM, rede, impressão, Windows Update, drivers,
programas…), com confirmação e novo teste no fim. Também roda sozinho, em **Configuração do servidor › Diagnóstico agendado**.

<p align="center"><img src=".github/media/diagnostico.gif" width="900" alt="Diagnóstico: lista com notas, testes, nota de saúde por etapa e botão Corrigir"></p>

### 🖥️ Controle remoto

**Conectar** abre a tela do computador. Conforme a regra do grupo, o usuário vê um pedido de permissão, que por padrão aceita
sozinho em 30 segundos.

<p align="center"><img src=".github/media/controle-remoto.gif" width="900" alt="Controle remoto: pedido de permissão, atalhos, chat, arquivos, painel do computador e encerrar com anotação"></p>

- **Atalhos:** Menu Iniciar, Executar, Gerenciador de Tarefas, Alt+Tab, Ctrl+Alt+Del, Bloquear…
- **Copiar e colar** texto e arquivos, nos dois sentidos.
- **Arquivos:** enviar (ou arrastar para a tela) e baixar navegando pelo disco.
- **Tela preta** (Windows): o usuário vê um aviso de manutenção e fica sem teclado e mouse; você continua vendo tudo.
- **Som** do computador, ligado ao conectar.
- **Windows:** trocar de usuário e reiniciar. A página espera o computador e reconecta.
- **Painel** lateral com os dados do computador, terminal e envio de arquivos.
- **Encerrar** pede a anotação do que foi feito e, com o GLPI configurado, registra num chamado.

**O que o usuário vê**

<table>
<tr>
<td width="50%"><img src=".github/media/pedido-de-acesso.png" alt="Pedido de acesso remoto na tela do usuário, com Recusar e Permitir acesso"></td>
<td width="50%"><img src=".github/media/chat-do-usuario.png" alt="Durante o acesso: chat com o técnico e botão Encerrar acesso"></td>
</tr>
<tr>
<td align="center"><sub>O pedido de acesso, com texto e cores que você personaliza.</sub></td>
<td align="center"><sub>Durante o acesso: quem está conectado, o chat e o botão Encerrar acesso.</sub></td>
</tr>
</table>

### 🆘 App de suporte

Para atender um computador que ainda não está no painel. O usuário baixa **um arquivo só** em **Downloads** e escolhe:

- **Instalar:** o computador entra no painel;
- **Apenas executar:** compartilha a tela só agora, com um código, sem instalar nada e sem senha de administrador.

O técnico abre **Controle remoto** e digita o código. O app se atualiza sozinho e só fala com o seu servidor.

<p align="center"><img src=".github/media/app-de-suporte.png" width="430" alt="App de suporte com o código para passar ao técnico"></p>

### 🚀 Deploy

**Atividade** mostra o que está em andamento, com o resultado em cada computador. A **Biblioteca** guarda os scripts (PowerShell, CMD e
Bash) e os pacotes. **Nova implantação** guia em quatro passos: o quê, onde, quando e revisar.

- **Pacotes** com condições e várias etapas: instalador MSI, EXE ou Linux (até 4 GB), winget, Windows Update, registro e scripts.
- **Quando:** agora, com data marcada ou de hora em hora, por dia, semana ou mês, só no horário permitido.
- **Offline?** Recebem quando voltarem. Se falhar, tenta de novo.

<p align="center"><img src=".github/media/deploy.gif" width="900" alt="Deploy: atividade, resultado por computador, biblioteca e nova implantação"></p>

### 🔔 Monitoramento, políticas e relatórios

**Monitoramento** abre um incidente quando a regra dispara e avisa também quando resolve. **Modo manutenção** silencia os avisos.
**Políticas** dizem o que cada grupo precisa ter: quem entra no grupo recebe, e tudo é conferido de novo sozinho. **Relatórios** manda
inventário, conformidade, acessos e incidentes por e-mail, com CSV, ou por webhook.

<p align="center"><img src=".github/media/monitoramento.gif" width="900" alt="Monitoramento: incidentes abertos, regras e políticas por grupo"></p>

### 🧾 Sessões, perfis e personalização

**Sessões remotas** guarda cada acesso, com a anotação, o chamado e a gravação. Em **Administração** ficam usuários, grupos, perfis
de acesso, tags e o registro de quem mudou o quê. Em **Personalização**, a cara do painel, do app e dos e-mails.

<p align="center"><img src=".github/media/administracao.gif" width="900" alt="Sessões remotas, perfis de acesso, personalização com prévia e configuração do servidor"></p>

## 🧭 Como funciona

```mermaid
flowchart LR
    T["Técnico<br>(navegador)"] <-- "painel e controle" --> S["Servidor Monitaris<br>Docker ou Ubuntu"]
    A["Agente<br>(serviço no computador)"] <-- "conexão de saída" --> S
    A -- "abre quando há acesso" --> D["App do usuário<br>(captura a tela)"]
    D <-- "tela, som e arquivos" --> S
    S -. "anotação" .-> G["GLPI"]
    S -. "avisos e relatórios" .-> N["E-mail / webhook (n8n)"]
```

1. O **agente** roda como serviço e mantém uma conexão de saída com o servidor. Nenhuma porta é aberta no computador, e ele se
   identifica com uma **chave** que só ele tem.
2. No acesso remoto, o agente abre o **app do usuário**, que pede o aceite (conforme o grupo) e transmite a tela.
3. **Tudo passa pelo seu servidor**, que confere as permissões do técnico em cada ação e registra a sessão.

<a id="instalacao"></a>

## 📦 Instalação

### Docker (recomendado)

Requisitos: Docker e Docker Compose.

```bash
mkdir -p ~/monitaris && cd ~/monitaris
curl -fsSLO https://raw.githubusercontent.com/MichaelRodriguesOficial/Monitaris/master/docker-compose/docker-compose.yml
curl -fsSL https://raw.githubusercontent.com/MichaelRodriguesOficial/Monitaris/master/docker-compose/.env.example -o .env
docker compose up -d
```

Acesse `http://IP_DO_SERVIDOR:5000` e clique em **Cadastrar**. A primeira conta vira administradora do servidor e da
organização, e o cadastro público é desativado em seguida.

| | |
|---|---|
| **Dados** | Volume `monitaris-data`, montado em `/app/AppData`: banco SQLite, logs, gravações e chaves de criptografia. **Faça backup dele.** |
| **Pasta do host** | Monte `/sua/pasta:/app/AppData` e rode `sudo chown -R 1654:1654 /sua/pasta` (o container roda como `app`). |
| **Versão** | `MONITARIS_TAG` no `.env`: `latest` ou uma versão fixa, como `1.74.0`. |
| **Atualizar** | `docker compose pull && docker compose up -d` |

A imagem também está em `ghcr.io/michaelrodriguesoficial/monitaris`.

<a id="vindo-do-remotely"></a>

<details>
<summary><b>Já usa o Remotely (até a v1.73.1)? Como passar para o Monitaris</b></summary>
<br>

1. Faça backup do volume ou da pasta `AppData`.
2. No seu `docker-compose` (ou no aaPanel), troque **só a imagem**: de `michechel10/remotely` para `michechel10/monitaris`.
   Volume, rede e variáveis `Remotely_*` ficam como estão. O banco `Remotely.db` é reconhecido.
3. Recrie o container. Usuários, computadores, grupos e chaves continuam os mesmos.
4. Os agentes se atualizam sozinhos: instalam o serviço `Monitaris_Service`, conferem se ele ficou rodando e só então tiram o
   antigo. Se o novo não subir, o antigo volta. O computador mantém o mesmo ID no painel.

Para testar num computador antes de todos, desligue **Configuração do servidor › Atualizar agentes sozinho** antes de
trocar a imagem e use **Atualizar agente** nele.

Webhooks continuam mandando também os cabeçalhos `X-Remotely-*`, e os scripts de pacotes ainda recebem `REMOTELY_PACKAGE_DIR`.
Sem Docker, use o `monitaris_upgrade.sh`: ele reconhece a instalação em `/var/www/remotely`.

</details>

### Ubuntu (sem Docker)

Para Ubuntu 22.04 e 24.04. O script instala o ASP.NET Core Runtime 10 e o Nginx (com HTTPS opcional pelo Let's
Encrypt), baixa o servidor do último release e cria o serviço `monitaris`.

```bash
curl -fsSLO https://raw.githubusercontent.com/MichaelRodriguesOficial/Monitaris/master/monitaris_install.sh
chmod +x monitaris_install.sh
sudo ./monitaris_install.sh                              # ou: sudo MONITARIS_VERSION=v1.74.0 ./monitaris_install.sh
```

| Script | Para que serve |
|---|---|
| `monitaris_install.sh` | Instalação completa (runtime, Nginx, SSL, serviço). A opção 2 só verifica ou renova o certificado. |
| `monitaris_upgrade.sh` | Atualiza para o último release (ou `--version vX.Y.Z`), com backup, e volta à versão anterior se algo falhar. Também `--list-backups` e `--rollback NOME`. |
| `monitaris_remove.sh` | Remove a instalação, com um backup final do banco. |

Os arquivos ficam em `/var/www/monitaris` (dados em `AppData`). O servidor escuta só em `127.0.0.1:5000`; o acesso externo
passa pelo Nginx.

### Agentes nos computadores

| Quero… | Use |
|---|---|
| Que o próprio usuário instale | O **app de suporte**, em **Downloads**, opção **Instalar**. |
| Instalar por comando, GPO ou script | O comando pronto em **Downloads** (Windows, Ubuntu e Debian). |
| Já colocar num grupo e com tags, ou instalar no macOS | **Instalar agente**, que monta o comando com o que você escolher. |

Os agentes se atualizam sozinhos quando o servidor é atualizado.

<details>
<summary><b>HTTPS e proxy reverso (Nginx, aaPanel, Caddy, Cloudflare)</b></summary>
<br>

Use um proxy reverso com HTTPS na frente do Monitaris. Ele precisa repassar o `Host` original, os cabeçalhos
`X-Forwarded-Proto` e `X-Forwarded-For` e suportar WebSockets. O `X-Forwarded-Host` é ignorado de propósito (evita que
alguém troque o endereço dos links de e-mail).

O servidor só aceita esses cabeçalhos de proxies conhecidos: loopback e o gateway da rede Docker (`172.28.0.1`) são
liberados sozinhos; outros, cadastre em **Configuração do servidor › Rede e registros**.

```nginx
location / {
    proxy_pass         http://127.0.0.1:5000;
    proxy_http_version 1.1;
    proxy_set_header   Upgrade $http_upgrade;
    proxy_set_header   Connection "upgrade";
    proxy_set_header   Host $host;
    proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header   X-Forwarded-Proto $scheme;
    proxy_buffering    off;
    proxy_cache        off;
    proxy_read_timeout 1h;
}
```

**aaPanel:** o proxy já vem com WebSocket e `X-Forwarded-For`; falta o esquema. Em **Site → (seu site) → Proxy de URL →
Config**, no campo "Catálogo Proxy", coloque `proxy_set_header X-Forwarded-Proto $scheme;`. Não use as "Configurações
personalizadas" do bloco `server`: o Nginx não repassa `proxy_set_header` para uma `location` que já define os seus.

Se o proxy não puder ser configurado direito, ligue **Forçar HTTPS nos agentes** em **Configuração do servidor › Segurança**.

</details>

<a id="configuracao"></a>

## ⚙️ Configuração

Quase tudo é feito no painel, sem editar arquivos.

| Onde | O que configurar |
|---|---|
| **Configuração do servidor › Acesso remoto** | Aceite do usuário, encerrar sessão parada, gravação e aviso por e-mail ou webhook quando alguém acessa. |
| **Configuração do servidor › Segurança** | 2FA obrigatório, regras de senha, bloqueio após tentativas, HTTPS, HSTS e **Exigir chave nos agentes**. |
| **Configuração do servidor › GLPI** | Endereço, App-Token e token do usuário da API REST, para a anotação virar acompanhamento ou chamado. |
| **Configuração do servidor › E-mail (SMTP)** | Servidor de e-mail para avisos, relatórios e redefinição de senha. |
| **Configuração do servidor › Recursos** | Conformidade, localização e diagnóstico agendado. |
| **Administração › Grupos de dispositivos** | Por grupo: aceite do usuário, tela preta, gravação e aviso de sessões. |
| **Administração › Perfis de acesso** | O que cada técnico pode fazer e quais grupos enxerga. |
| **Personalização** | Nome, ícone, cores e textos do painel e do app, e os modelos de e-mail. |

<details>
<summary><b>Variáveis de ambiente</b></summary>
<br>

No Docker, ajuste o `.env`:

| Variável | Padrão | Descrição |
|---|---|---|
| `MONITARIS_TAG` | `latest` | Versão da imagem. |
| `MONITARIS_BIND` / `MONITARIS_PORT` | `0.0.0.0` / `5000` | Endereço e porta no host. Com proxy reverso na mesma máquina, use `127.0.0.1`. |
| `TZ` | `America/Sao_Paulo` | Fuso horário do servidor. |
| `MONITARIS_DB_PROVIDER` | `SQLite` | `SQLite`, `SQLServer` ou `PostgreSQL`. |
| `MONITARIS_SQLSERVER_CONNECTION` / `MONITARIS_POSTGRES_CONNECTION` | vazio | String de conexão, se não usar SQLite. |
| `MONITARIS_ENABLE_SWAGGER` | `true` | Documentação da API em `/swagger`, só para administradores. |
| `MONITARIS_ALLOWED_FRAME_ANCESTORS` | vazio | Origens que podem exibir o Monitaris em `<iframe>` (ex.: `https://glpi.suaempresa.com.br`). |
| `MONITARIS_AUTH_RATE_LIMIT` | `20` | Tentativas de login, cadastro e redefinição por IP por minuto. |

Sem Docker, as mesmas opções ficam no `appsettings.json` (`ApplicationOptions` e `ConnectionStrings`). Há também
`TrustPrivateNetworkProxies`, que define de quem aceitar `X-Forwarded-*`: sem valor, só da rede do contêiner no Docker; `true`, de
qualquer rede privada; `false`, só do loopback e dos proxies conhecidos.

</details>

<details>
<summary><b>API</b></summary>
<br>

Crie uma chave em **Integrações › Chaves de API** e envie no cabeçalho `X-Api-Key: {id}:{segredo}`.

```http
POST https://monitaris.suaempresa.com.br/api/Scripting/ExecuteCommand/PSCore/{deviceId}
X-Api-Key: 00000000-0000-0000-0000-000000000000:SEU_SEGREDO
Content-Type: text/plain

Get-Location
```

| Endereço | Para que serve |
|---|---|
| `GET /api/Devices` e `/api/Devices/{id}/inventory` | Computadores e o inventário completo de um deles. |
| `GET /api/inventory/software` | Softwares instalados. |
| `GET /api/compliance` | Conformidade dos computadores. |
| `GET /api/monitoring/incidents` | Incidentes do monitoramento. |
| `GET` e `POST /api/deploy/jobs` | Acompanhar e criar implantações. |
| `GET /api/reports/{tipo}` | Os mesmos relatórios do painel. |
| `POST /api/Alerts/Create` | Criar alertas no painel, com e-mail e webhook. |

A lista completa está em **Integrações › Documentação da API** (`/swagger`), só para administradores.

</details>

<a id="seguranca"></a>

## 🔐 Segurança

| Preocupação | Como é tratada |
|---|---|
| **Um computador infectado se passar por outro** | Cada agente gera uma **chave secreta própria**, e o servidor guarda só o hash. Tentativas erradas são recusadas e geram alerta. |
| **Quem pode fazer o quê** | As permissões do perfil são conferidas no servidor em cada ação, não só escondendo botões. |
| **Usuário do computador** | Aceite por grupo, aviso de sessão na tela e botão **Encerrar acesso**. |
| **Comandos e imagem da sessão** | Só passam depois do aceite e só para quem está na sessão. |
| **Login** | 2FA (opcional ou obrigatório), regras de senha, bloqueio após tentativas erradas e limite por IP. |
| **App de suporte** | O endereço do servidor é fixo no app: não dá para apontá-lo para outro. |
| **Ações graves** | Apagar dados e ver a chave do BitLocker são só para administradores, com confirmação e registro. |
| **Registro** | Sessões, com IP do técnico e gravação, e mudanças de usuários, grupos e perfis em **Atividade**. |

Use sempre HTTPS, ligue o 2FA e, depois que todos os agentes tiverem chave, ligue **Exigir chave nos agentes**.

<a id="problemas"></a>

## 🛠️ Solução de problemas

<details>
<summary><b>O painel abre, mas os botões não respondem</b></summary>
<br>

O painel usa uma conexão em tempo real (WebSocket em `/_blazor`). Confira os cabeçalhos `Upgrade` e `Connection` no proxy, o cache do
proxy desligado para o site e, no Cloudflare, WebSockets ligado e Rocket Loader desligado.
</details>

<details>
<summary><b>O agente não aparece como online</b></summary>
<br>

Confira se o computador alcança o endereço do servidor. Se o agente parou, abra o **app de suporte** nesse computador: ele percebe e
conserta a instalação. Se ele já conectou alguma vez, veja também **Logs do agente** na janela do computador. Com **Exigir chave nos
agentes** ligado, agentes antigos são recusados até atualizarem.
</details>

<details>
<summary><b>Um computador parou de conectar depois de formatado, restaurado ou clonado</b></summary>
<br>

A chave do agente mudou e o servidor ainda espera a antiga. O painel mostra o alerta "Conexão recusada". Na janela do
computador, use **Redefinir chave do agente**: o próximo agente que conectar com aquele ID registra a chave nova.
</details>

<details>
<summary><b>Win+R abre o Executar no meu computador, não no remoto</b></summary>
<br>

Fora da tela cheia, o seu Windows pega os atalhos com a tecla Windows antes do navegador. Use o menu **Atalhos** da barra
ou entre em tela cheia, que manda Win, Alt+Tab e afins ao computador remoto.
</details>

<details>
<summary><b>A imagem não usa H.265, ou não sai som em Opus</b></summary>
<br>

O H.265 precisa de um codificador na placa de vídeo do computador (Intel, NVIDIA ou AMD) e de Chrome ou Edge atual. Sem isso, o vídeo
usa H.264 ou JPEG sozinho. O som em Opus também depende do Chrome ou Edge atual; nos outros navegadores ele toca num formato mais pesado.
</details>

<details>
<summary><b>A tela preta não liga</b></summary>
<br>

Ela precisa do Windows 10 versão 2004 ou mais novo. O grupo do computador também pode estar com a tela preta desativada.
</details>

<details>
<summary><b>A anotação não chegou ao GLPI</b></summary>
<br>

A anotação fica salva no histórico mesmo assim, e o visualizador mostra o motivo. Confira em **Configuração do servidor › GLPI** o
endereço, o App-Token e o token do usuário, e se a API REST está ligada no GLPI (**Configurar › Geral › API**). Para
acompanhamento, o chamado precisa existir e o usuário da API precisa poder vê-lo.
</details>

<details>
<summary><b>A gravação da sessão não aparece</b></summary>
<br>

A gravação é feita pelo navegador do técnico e enviada ao servidor durante a sessão. Ligue a gravação no grupo do
computador (ou **Gravar todas as sessões** em **Configuração do servidor › Acesso remoto**). As gravações ficam em
`AppData/recordings` e só administradores da organização veem o link.
</details>

## 🧪 Desenvolvimento

<details>
<summary><b>Compilar, testar e publicar</b></summary>
<br>

- **SDK:** .NET 10. O Windows é necessário para compilar a solução inteira (`Desktop.Win`).
- **Agentes:** `pwsh Utilities/Build-Agents.ps1` gera os agentes, o app do usuário e o `AgentVersion.txt` em
  `Server/wwwroot/Content`.
- **Visualizador:** os `.ts` de `Server/wwwroot/src` são compilados para `.js` no build (requer Node.js); os `.js` também
  ficam versionados.

```bash
dotnet build Monitaris.sln
dotnet test
dotnet run --project Server                       # só o servidor
docker build -f Server/Dockerfile -t monitaris:dev .
```

**CI:** a cada push e PR, os testes rodam e os agentes são compilados no Windows; a imagem Docker passa por um teste de
fumaça (sobe o container, migra o banco, cadastra o primeiro usuário e confere login, permissões, Swagger e cabeçalhos).

**Nova versão:** altere `VERSION`, adicione a seção no `CHANGELOG.md` e faça o push no `master`. O workflow cria a tag e o
release com os pacotes (e SHA-256) e publica a imagem no Docker Hub e no GHCR.

</details>

<a id="apoie"></a>

## ☕ Apoie o projeto

<div align="center">

**Curtiu o Monitaris?** É um projeto independente e de código aberto, mantido com cuidado para que equipes de TI tenham
acesso remoto, inventário e diagnóstico no próprio servidor, sem licença por técnico. Se ele facilita o dia a dia da sua
equipe, você pode me pagar um café 💚. É totalmente opcional: uma ⭐ no repositório, um relato de bug, uma ideia ou um PR
ajudam tanto quanto.

<table>
<tr>
<th width="50%">🌎 De qualquer lugar</th>
<th width="50%">🇧🇷 Do Brasil, via Pix</th>
</tr>
<tr>
<td align="center" valign="middle">

<a href="https://github.com/sponsors/MichaelRodriguesOficial"><img src="https://img.shields.io/badge/Sponsor%20no%20GitHub-%E2%9D%A4-db61a2?style=for-the-badge&logo=githubsponsors&logoColor=white" alt="Sponsor no GitHub"></a>

<sub>Uma vez ou todo mês, qualquer valor.<br>O GitHub não cobra taxa de patrocínios pessoais.</sub>

</td>
<td align="center" valign="middle">

<img src=".github/media/pix-qrcode.png" alt="QR code Pix" width="180"><br>
<sub>Aponte a câmera do app do seu banco</sub>

<details>
<summary><sub>Pix copia e cola</sub></summary>

```
00020126820014br.gov.bcb.pix01363d43ffaa-4b56-45ed-b038-ba7407c0a9750220Cafe para o Remotely5204000053039865802BR5917MICHAEL G R SILVA6009SAO PAULO62070503***63040BF1
```

</details>

</td>
</tr>
</table>

</div>

## 📄 Créditos e licença

Fork mantido por **Michael Rodrigues** · [github.com/MichaelRodriguesOficial](https://github.com/MichaelRodriguesOficial)

Projeto original: [immense/Remotely](https://github.com/immense/Remotely), de Jared Goodwin (Immense Networks) e
colaboradores. Licença [GPL-3.0](LICENSE), a mesma do projeto original. As bibliotecas de terceiros estão na página
**Sobre** do sistema.
