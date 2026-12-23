# Changelog

> Até a v1.73.1 o projeto se chamava **Remotely**. As versões anteriores abaixo citam os nomes daquela época.

## v1.74.0 — O Remotely agora se chama Monitaris

**Nome e logo novos**
- Painel, app de suporte, agente, instaladores, e-mails, API e documentação com o nome **Monitaris**.
- Logo novo: o "m" com o ponto verde de "online". Está no painel, na aba do navegador, nos programas e nos atalhos. Os arquivos (SVG, PNG em vários tamanhos, `.ico` e favicon) ficam em `Assets/logo`.
- Quem usa nome e ícone próprios na **Personalização** continua com os seus.

**Como atualizar**
- Docker: troque **só a imagem**, de `michechel10/remotely` para `michechel10/monitaris`. Volume, rede e variáveis `Remotely_*` ficam como estão, e o banco `Remotely.db` é reconhecido.
- Para testar num computador antes de todos, desligue **Configuração do servidor › Atualizar agentes sozinho** antes de trocar a imagem e use **Atualizar agente** nele.

**Agentes já instalados**
- Migram sozinhos: o serviço passa a `Monitaris_Service` (Linux: `monitaris-agent`) e a pasta a `Arquivos de Programas\Monitaris`. O computador mantém o ID, a chave, os grupos e o histórico.
- O agente antigo só é retirado depois que o novo fica rodando. Se o novo não subir, o antigo volta sozinho.
- Linux: o pacote de atualização é conferido antes de apagar a versão atual, como já era no Windows.

**O que continua aceitando o nome antigo**
- Webhooks mandam os cabeçalhos `X-Monitaris-*` e também os `X-Remotely-*`.
- Os scripts de pacotes recebem `MONITARIS_PACKAGE_DIR` e também `REMOTELY_PACKAGE_DIR`.
- Os endereços `/Content/Install-Remotely.ps1` e `/Content/Remotely-*.zip` levam aos arquivos novos.
- Servidor sem Docker: `monitaris_upgrade.sh` reconhece a instalação em `/var/www/remotely`.

## v1.73.1 — Textos antigos corrigidos

- **Relatórios:** a página não cita mais "aceites do termo", recurso que já tinha saído.
- **Configuração do servidor › Acesso remoto** e **Políticas:** o caminho indicado agora é o do menu atual, **Administração › Grupos de dispositivos**.
- **remotely_upgrade.sh:** a ajuda e as mensagens de backup mostram o nome certo do script.
- **Docker:** o `docker-compose.yml` e o `.env.example` instalavam a versão 1.2.1 por padrão; agora instalam a mais recente.
- **README** refeito para a versão atual, com imagens novas.
- **GitHub:** o modelo de pull request não pede mais para ceder os direitos à Immense Networks, e o de relato de erro aponta para o README deste projeto.

## v1.73.0 — Acompanhar diagnósticos e reparos de verdade

**Reparo "Instalar drivers do Windows Update"**
- Monitor ao vivo, atualizado a cada 20 segundos, independente do script:
  - **Andamento:** "Rodando há X min · conferido às HH:mm:ss".
  - **Baixado até agora:** quanto o Windows Update já baixou desde o início.
  - **Último aviso do Windows Update:** o evento mais recente do próprio Windows (download começou, instalação começou, instalado, falhou), com a hora. Falhas aparecem em amarelo.
  - **Instalador do Windows:** se está trabalhando (TiWorker, TrustedInstaller, DrvInst...) ou parado.
- Se ficar 10 minutos sem download, sem aviso e sem instalador trabalhando, o andamento fica amarelo e avisa que o Windows Update pode estar preso.
- Cada driver mostra desde que horas está baixando ou instalando.
- No resultado final fica o tempo total e o último aviso do Windows Update.

**Todos os diagnósticos e reparos**
- O agente manda sinal de vida a cada minuto, mesmo quando um passo demora.
- O painel mostra "rodando há X min" e a hora da última notícia do agente, atualizando sozinho.
- Se o agente ficar 3 minutos sem dar notícia, aparece um aviso explicando que ele pode ter perdido a conexão e que dá para cancelar. O teste de memória (que reinicia o computador) não mostra esse aviso.

## v1.72.4 — Reparo de drivers mostra o andamento

- Diagnóstico › Reparos › "Instalar drivers do Windows Update": agora mostra o passo a passo. Primeiro "Procurando drivers novos", depois um item por driver encontrado ("Na fila", "Baixando...", "Instalando...") e, no fim, o resultado de cada um. Antes era um passo só ("Baixando e instalando...") por até 40 minutos, sem sinal de vida.
- Os drivers são baixados e instalados um de cada vez: um driver que trava ou falha não impede os outros. O limite total passou para 60 minutos.
- Agente: se a conexão com o servidor cair bem na hora em que um diagnóstico ou reparo termina, o resultado é guardado e enviado quando a conexão voltar. Antes ele se perdia e o painel ficava em "executando" até dar "Sem resposta".

## v1.72.3 — Botão de localizar no Mapa

- Mapa: o botão de localizar de cada computador ficava em cima do nome e escondia a data e o endereço. Agora fica à direita da linha, e o nome e a posição aparecem inteiros.

## v1.72.2 — Correções dos testes no DESKTOP-AS5GNJ3

- Controle remoto: Ctrl+V às vezes digitava só um "v" lá. Acontecia quando o Ctrl era solto antes de o texto copiado terminar de chegar ao computador remoto (conexão mais lenta). Agora, se o Ctrl já foi solto, o Ctrl+V é mandado completo.
- Controle remoto: depois de recarregar a página do acesso (F5), a tela "Sessão encerrada" volta a mostrar o botão "Reconectar", que abre uma sessão nova no mesmo computador. O endereço do acesso agora leva o ID do computador; o servidor continua conferindo login e permissão ao reconectar.
- Atalho da área de trabalho, menu Iniciar e ícone da bandeja: o comando agora é só `--mode Attended` / `--mode Tray`, sem `--host` e `--org-id`. Eles já eram ignorados (o app sempre usa o servidor do agente instalado, numa pasta que só administrador altera), mas mostravam o endereço do servidor e o ID da organização para quem abrisse as propriedades do atalho. O agente refaz os atalhos antigos sozinho uma vez.
- Terminal (PowerShell 7): acentos na saída de comandos do Windows (netsh, ipconfig, etc.) saíam trocados ("critÃ©rios"). Agora saem certos.

## v1.72.1 — Atualização não apaga mais o agente com pacote ruim

- Instalador do Windows: antes de parar e apagar o agente atual, confere se o pacote baixado abre e tem o `Remotely_Agent.exe`. Se não tiver, baixa de novo direto do servidor; se continuar ruim, para sem mexer em nada e o agente atual continua funcionando. O tamanho do arquivo e o erro vão para o log `Remotely_Install.txt`.
- Agente (Windows e Linux): faz a mesma conferência do pacote antes de rodar o instalador da atualização.
- Causa: no DESKTOP-AS5GNJ3 o pacote da atualização chegou inválido (o log mostrou erro ao abrir o zip). O instalador antigo só descobria isso depois de já ter apagado o serviço e os arquivos, e o computador ficava sem agente.

## v1.72.0 — Mapa com todos os computadores e reparo do agente

**Mapa (Dispositivos › Mapa)**
- A lista ao lado do mapa agora mostra todos os computadores, não só os que já tinham posição. Os sem posição aparecem como "Sem posição ainda" (online) ou "Offline, sem posição".
- Ao abrir o mapa, os computadores online sem posição (ou com posição de mais de 6 horas) são localizados sozinhos, até 3 ao mesmo tempo, e entram no mapa assim que a posição chega. Se não der, a lista mostra o motivo.
- Cada computador online tem um botão para localizar agora, e há um botão para localizar todos os online de uma vez (precisa da permissão "gerenciar dispositivos").

**Agente**
- App de suporte: quando o agente está instalado mas parado (por exemplo, uma atualização que não terminou), o app volta a oferecer "Instalar", que repara a instalação. Antes ele dizia que o suporte já estava instalado e não deixava instalar de novo.
- Depois de instalar pelo app, ele espera o agente realmente rodar (até 1 minuto), e não só o arquivo de configuração aparecer.
- Instalador do Windows (também usado na atualização): para o serviço antes de excluí-lo, fecha qualquer programa aberto de dentro da pasta do agente, espera o serviço antigo sumir antes de criar o novo e tenta extrair os arquivos até 5 vezes. Assim um arquivo preso não deixa mais o computador sem agente.

## v1.71.0 — Revisão de segurança e limpeza

**Segurança**
- Atualização do agente: o instalador e o pacote agora são baixados numa pasta nova, com nome aleatório, que só o administrador do sistema acessa (no Linux, permissão 0700). Antes iam para um nome fixo na pasta temporária, e no Linux um usuário comum da máquina podia trocar o instalador antes de ele rodar como root.
- No Linux, o instalador da atualização é chamado com os argumentos separados (sem montar uma linha de comando com os caminhos).
- Localização do computador (Windows): o script que lê a posição roda numa pasta aleatória própria, que é apagada no fim.
- Deploy: o nome de cada arquivo do pacote é usado sem pastas, para não escrever fora da pasta de trabalho do agente.
- Servidor: novos cabeçalhos `Permissions-Policy` (sem câmera, microfone, localização do navegador, pagamentos e USB) e `Content-Security-Policy` com `object-src 'none'` e `base-uri 'self'`. A opção de origens que podem embutir o painel (`AllowedFrameAncestors`) não aceita mais `;` para acrescentar regras ao cabeçalho.
- Imagem Docker: estágio que prepara os instaladores passou do Alpine 3.20 (sem suporte) para o 3.23.
- CI: ações do GitHub atualizadas para as versões que rodam no Node 24 (checkout, setup-dotnet, cache, artefatos e Docker).

**Correções**
- Deploy: os painéis Atividade e Implantação não desfaziam as inscrições de mensagens ao fechar (ficavam recebendo avisos depois de sair da página). Agora desfazem.

**Limpeza (nada muda no uso)**
- Removidas cerca de 60 declarações de funções do Windows e do Linux que não eram usadas (GDI32 e SECUR32 inteiros, boa parte do User32, ADVAPI32 e X11), com as estruturas e constantes delas.
- Removidos do servidor: o serviço de "carregando" que nada chamava (LoaderService e o componente dele), os componentes TabControl, DropdownButton e FileInputButton, métodos sem uso do serviço de dados (configurações antigas de grupo e lista de agendamentos), a função de rolar até um elemento e a opção antiga `RemoteControlRequiresAuthentication` (o controle remoto sempre exige login).
- Removidas imagens que nenhuma página usava (banners e ícones antigos) e pacotes NuGet sem uso no servidor (CommunityToolkit, cliente SignalR, RecyclableMemoryStream, ferramentas de contêiner do Visual Studio e restauração do LibMan no build, já que as bibliotecas estão no repositório). No projeto compartilhado saíram `System.Text.Json` e `System.ComponentModel.Annotations`, que já vêm no .NET 10.
- Outros métodos e propriedades sem uso no agente e no app (botão direito antigo do Linux, partes do relógio de testes, etc.).

## v1.70.0 — Sai a conexão direta

- A conexão direta (WebRTC, desde a v1.66.0) foi retirada, junto com a biblioteca SIPSorcery. Tudo volta a passar pelo servidor, como antes da v1.66.0. Continuam o vídeo H.265/H.264 por hardware, o som em Opus, os 60 quadros por segundo e as demais melhorias.
- Motivos: a única versão do SIPSorcery com licença compatível com a GPL (8.0.11) tem uma falha conhecida (GHSA-28gm-jrmw-xx93), e as versões corrigidas têm uma restrição de uso incompatível com a licença do projeto.
- O app de suporte fica menor (sai a biblioteca e as dependências dela).
- O agente apaga a regra do Firewall do Windows que a v1.67.1 criou para a conexão direta ("Remotely Desktop Unattended").
- Configuração do servidor › Acesso remoto: saem a opção "Conexão direta" e os campos de STUN e TURN. O serviço coturn e as variáveis TURN_* saíram do docker-compose e do .env de exemplo.

## v1.69.0 — Vídeo depois de reiniciar e limpeza do código

**Vídeo**
- Corrigido: depois de reiniciar o computador (ou trocar de usuário, ou a tela mudar de tamanho), a imagem podia ficar borrada, com blocos ou verde, e travar. O app reaberto no computador começa um vídeo novo, mas o navegador continuava com o decodificador do vídeo anterior. Agora, a cada vídeo novo, o navegador abre um decodificador novo e espera o primeiro quadro-chave.

**Troca de usuário**
- Corrigido: depois de trocar de usuário, o técnico podia cair com "Tempo esgotado" enquanto a sessão continuava aberta no computador (com o chat). Numa troca, o Windows avisa várias vezes e o app é reaberto mais de uma vez em seguida; a imagem do pedido anterior, que já não ia chegar, desmontava a tela do pedido novo. Agora só o pedido mais recente conta, e o servidor não mostra "Tempo esgotado" quando já há um pedido mais novo. No computador, a transmissão antiga para assim que o técnico pede a imagem de novo.
- Corrigido: depois da troca, o nome do usuário na barra e no chat continuava sendo o de quem estava logado antes. O app da sessão agora informa quem está logado nela.
- O som continua ligado depois de reiniciar ou trocar de usuário (o app novo do computador recebe o pedido de som de novo).

**Limpeza**
- Removido o código que não era mais usado: o botão e a preferência de vídeo do visualizador, a antiga janela de grupos por usuário (Organização), funções de usuários que a tela não chamava mais e declarações do Windows sem uso. Nada muda no que aparece ou funciona.

**Segurança**
- Aviso: o SIPSorcery 8.0.11 (conexão direta) tem uma falha conhecida (GHSA-28gm-jrmw-xx93): um pacote UDP malformado derruba a conexão direta. O efeito é só a sessão voltar a passar pelo servidor, sem acesso ao computador. A correção existe só nas versões novas, cuja licença não é compatível com a GPL; se isso incomodar, dá para desligar a conexão direta em Configuração do servidor › Acesso remoto.

## v1.68.0 — Troca de sessão, técnicos fantasmas e melhorias de vídeo e som

**Acesso remoto**
- Corrigido: depois de reiniciar ou trocar de usuário no Windows, sobravam cópias antigas do app abertas (no BRA3IT002 havia três ao mesmo tempo para a mesma sessão). Elas continuavam respondendo pela sessão, apareciam como técnicos "pelo painel" no app do usuário, pediam outro reinício a cada troca de sessão e podiam derrubar a sessão da cópia nova ("Tempo esgotado" depois do login). Agora só a cópia mais nova fala pela sessão; a antiga solta o técnico e fecha sozinha.
- Trocar sessão do Windows: a lista agora mostra também os usuários logados que estão fora da tela ("Trocar usuário"), com nomes claros ("Na tela", "Fora da tela", "Área de trabalho remota"). Ao escolher alguém que está fora da tela, aparece a tela de entrada do Windows, como no "Trocar usuário": escolhe o usuário e digita a senha dele. Quem estava na tela continua logado.

**Vídeo**
- O botão "Vídeo" saiu do menu: o vídeo fica sempre ligado e escolhe sozinho H.265, H.264 ou JPEG, sem avisos.
- Quando a conexão direta abre ou cai no meio da sessão, ou um quadro chega fora de ordem, o navegador espera o próximo quadro-chave e pede um na hora. Antes a imagem podia ficar borrada ou com blocos até o próximo quadro-chave.

**Som**
- Menos cortes: a folga do som se ajusta à rede. Quando falta som no meio da reprodução, a folga cresce (até cerca de um terço de segundo) e volta a diminuir devagar quando a rede estabiliza.

## v1.67.1 — Conexão direta liberada no firewall

- Corrigido: a conexão direta nunca abria no Windows. O Firewall do Windows bloqueava a entrada de UDP no app de suporte, e a imagem continuava pelo servidor. O agente agora cria a regra "Remotely Desktop Unattended", só para UDP de entrada e só para o executável do app. Quem entra ainda precisa das credenciais da sessão, trocadas pelo servidor. A regra sai na desinstalação.
- App de suporte: o técnico conectado pelo painel aparece com o nome inteiro e "pelo painel" (a dica de como encerrar fica ao passar o mouse).

## v1.67.0 — Revisão do acesso remoto

**App de suporte**
- Corrigido: o botão "Copiar" (código e link) não copiava nada e não dava sinal. Agora usa a área de transferência do próprio Windows e mostra "Código copiado" só quando gravou de verdade (senão, "Não foi possível copiar").
- Corrigido: com o técnico conectado pelo painel, o app aberto pelo usuário dizia "Nenhum técnico conectado". Agora mostra o técnico, com a indicação "Pelo painel" (para encerrar, o aviso no canto da tela). As informações ficam numa pasta em ProgramData em que só o SYSTEM e os Administradores gravam, e o app só aceita arquivos e pasta cujo dono seja um deles.
- Com "Pode controlar" desmarcado, o técnico também não envia nem baixa arquivos e não liga a tela preta.

**Visualizador**
- O som já começa ligado ao conectar (Opus). Se o técnico desligar, a escolha fica guardada no navegador. Atenção: o som é tudo o que o computador toca, inclusive chamadas do Teams. Até o primeiro clique na página o navegador mantém o som mudo; o que chega nesse tempo é descartado, para não ficar atrasado depois.
- O botão agora se chama só "Vídeo" e vem ligado: usa H.265 quando o computador e o navegador permitem e, se não der, H.264 ou JPEG, sem avisos na tela.

**Segurança**
- O servidor só repassa teclado, mouse e demais comandos do técnico depois que a sessão foi aceita, e só para quem está nela. Mensagens grandes demais são descartadas.
- A imagem da tela só é entregue a quem está numa sessão aceita.
- A chave de acesso das sessões pelo painel é comparada em tempo constante.
- O nome do computador enviado pelo app é limpo (sem caracteres de controle, até 64 letras).
- Dependabot: o SIPSorcery fica fixo na 8.0.11 (versões novas têm licença incompatível com a GPL). O pedido automático de atualização (#93) foi fechado.

## v1.66.1 — Conexão direta ligada por padrão

- A conexão direta (imagem, som e cursor direto do computador para o navegador do técnico) agora vem ligada. Na mesma rede ou VPN funciona sem configurar nada; se não abrir, a imagem segue pelo servidor como antes. Dá para desligar em Configuração do servidor › Acesso remoto.
- STUN padrão: stun.l.google.com, para achar caminho direto também quando o técnico está fora da rede. Os campos de STUN e TURN ficaram em "Avançado" e são opcionais: o TURN (coturn) não é necessário para atualizar nem para usar a conexão direta.
- Quem já salvou a Configuração do servidor com a conexão direta desligada continua com ela desligada até ligar no painel.

## v1.66.0 — Vídeo H.265, 60 quadros/s e conexão direta (beta)

**Vídeo**
- H.265 (HEVC) por hardware: no Windows com codificador de vídeo da placa (Intel Quick Sync, NVIDIA, AMD) e navegador que mostra H.265 (Chrome e Edge atuais), a imagem usa H.265, com menos banda que o H.264 na mesma qualidade. Sem codificador H.265 por hardware, ou se o navegador não mostrar, segue em H.264, como antes. Se o H.265 der erro no meio da sessão, volta sozinho para H.264.
- Até 60 quadros por segundo (antes 30). O limite é 60: a tela só manda quadros novos no ritmo do monitor, e 120 só faria diferença em monitores de 120 Hz, com o dobro de uso de placa e de rede.
- O navegador agora mostra todos os quadros que chegaram juntos de uma vez, em vez de um por atualização da tela, e descarta quadros atrasados que chegam fora de ordem.

**Conexão direta (beta, desligada por padrão)**
- Em Configuração do servidor › Acesso remoto › Conexão direta: a imagem, o som e o cursor vão do computador direto para o navegador do técnico (WebRTC), sem passar pelo servidor. Menos atraso e menos uso do servidor.
- Teclado, mouse e permissões continuam passando pelo servidor (somente visualizar, controle, tela preta e limite de inatividade valem como antes).
- A negociação passa pelo servidor, e só o técnico já aceito na sessão consegue abrir a conexão direta com aquele computador.
- Se a conexão direta não abrir em alguns segundos, ou cair, tudo continua pelo servidor, sem o técnico fazer nada. Um aviso mostra quando a conexão direta está ativa.
- TURN próprio: o docker-compose traz o coturn (perfil "turn": `docker compose --profile turn up -d`), com senhas que valem 12 horas por sessão, geradas a partir de um segredo que fica só no servidor. Sem repasse por TCP e sem repasse para o próprio servidor.
- Biblioteca WebRTC do app: SIPSorcery 8.0.11, a última versão só com licença BSD-3 (compatível com a GPL do projeto). Ela traz junto uma biblioteca de criptografia antiga (Portable.BouncyCastle 1.9.0), usada só na conexão direta; por isso a opção fica em beta e desligada por padrão. O app de suporte fica alguns MB maior mesmo com a opção desligada.
- No Windows, o app abre uma porta UDP para a conexão direta; em alguns computadores o Firewall do Windows pode mostrar um aviso na primeira vez.

## v1.65.0 — Digitação rápida e áudio em Opus

**Controle remoto**
- Corrigido: digitar no controle remoto era lento (cerca de 3 teclas por segundo com a rede normal). Cada tecla esperava a ida e volta inteira até o servidor antes de mandar a próxima. Agora teclado e mouse saem na hora, na mesma ordem, sem esperar resposta. As permissões continuam sendo conferidas no servidor (somente visualizar, controle, tela preta).

**Áudio**
- O som do computador vai em Opus (48 kHz, estéreo, cerca de 96 kbps): mais qualidade com menos da metade da banda do formato anterior.
- Só nos navegadores que tocam Opus (Chrome e Edge atuais, pelo WebCodecs). Nos outros, e se mais alguém estiver ouvindo sem Opus, o som continua no formato anterior (ADPCM).
- Codificador Opus: Concentus (licença BSD-3, código C# puro, sem biblioteca nativa).

## v1.64.2 — Ícone volta ao padrão ao restaurar a Personalização

- Corrigido: em "Restaurar padrão" da Personalização, o nome do app voltava ao padrão no computador, mas os atalhos e o ícone da bandeja continuavam com o logo personalizado. Sem ícone na Personalização, o agente agora apaga o ícone personalizado e volta ao ícone do Remotely. Se o servidor não responder, o ícone atual continua (não volta ao padrão por engano).

## v1.64.1 — Pedido de conexão fecha quando o técnico desiste

- Corrigido: no suporte por código, se o técnico fechava a aba antes de o usuário responder, a janela "Pedido de conexão" (Sim/Não) ficava aberta para sempre, e acumulava uma por tentativa. Agora ela fecha sozinha quando o técnico sai.

## v1.64.0 — App de suporte mais compacto

- A janela do app agora tem a altura do conteúdo, em vez de 560 px fixos. A escolha entre Instalar e Apenas executar, a instalação e o código ficam sem espaço vazio embaixo.
- "Técnicos conectados" não ocupa mais uma caixa grande vazia. Sem técnico, aparece uma linha só. Cada técnico que entra acrescenta uma linha, com "Pode controlar" e o próprio botão "Desconectar". A partir de 5 técnicos, a lista ganha rolagem.
- Cabeçalho e espaçamentos um pouco menores.

## v1.63.0 — Menu Personalização e permissões das novidades

**Menu**
- Nova categoria **Personalização**, com "Painel e app" (nome, logo, cores e textos da organização) e "Modelos de e-mail". A Personalização saiu de Administração, e Modelos de e-mail saiu de Servidor.
- A página de Personalização tem atalho para os Modelos de e-mail (para SuperAdmin).

**Permissões**
- Painel e app: Administrador e SuperAdmin (é por organização).
- Modelos de e-mail: só SuperAdmin, porque o texto vale para os e-mails de todas as organizações (o logo, o nome e a cor continuam vindo da Personalização de cada uma).
- Fila de e-mails: só SuperAdmin (mostra e-mails de todas as organizações).
- Integrações (Chaves de API e Documentação da API): Administrador e SuperAdmin. A Documentação da API (/swagger) antes abria para qualquer usuário logado, mesmo sem aparecer no menu; agora só para administradores.
- A tabela "O que cada perfil pode fazer" (Perfis de acesso) ganhou as seções Personalização e Integrações e a linha Fila de e-mails.

## v1.62.2 — Ajustes na Aparência dos e-mails

- A cor do cabeçalho mostrava um roxo padrão mesmo quando o e-mail saía na cor da Personalização. Agora mostra a cor que vai sair, com a indicação "da Personalização".
- Botões da tela de modelos não quebram mais em duas linhas.

## v1.62.1 — Ajuste na tela de Modelos de e-mail

- Aparência: os textos das opções ficavam espremidos numa coluna fina. Agora os interruptores ficam à direita e os campos de texto embaixo do título.

## v1.62.0 — Modelos de e-mail e e-mail "como saiu"

**Modelos de e-mail (Servidor › Modelos de e-mail)**
- Cada e-mail que o servidor manda tem um modelo editável: teste, conta criada, convite, confirmar conta, redefinir senha, código de senha, acesso remoto aberto, monitoramento, script com erro, relatório e pedido de suporte.
- Assunto e texto em HTML com variáveis (`{{computador}}`, `{{tecnico}}`, `{{link}}`...). A lista de variáveis de cada modelo aparece na tela, e um clique copia. Os valores entram sempre como texto, nunca como HTML (o que vem do computador ou do formulário público não consegue injetar nada).
- Prévia ao lado, atualizada enquanto digita, com valores de exemplo e a Personalização da organização. "Enviar teste para mim" manda o e-mail como está na tela; "Restaurar o padrão" volta ao texto original.
- Aparência de todos os e-mails: cabeçalho com o logo e o nome da Personalização, cor do cabeçalho, texto do cabeçalho e rodapé. O logo vai dentro do e-mail (o Outlook não bloqueia).
- Os e-mails antigos em inglês (convite pela API) passaram a usar os modelos em português. Os relatórios por e-mail ficaram com a tabela formatada para Outlook e Gmail.

**Fila de e-mails**
- "Ver o e-mail" mostra o e-mail exatamente como saiu: moldura, logo, cores e anexos listados.
- Nos e-mails com link de acesso ou código (senha, convite, conta), o resto do e-mail continua guardado e só o link ou o código aparece como "[removido por segurança]".

## v1.61.0 — Fila de e-mails, Downloads mais simples e menu reorganizado

**Fila de e-mails (Servidor › Fila de e-mails)**
- Como a fila de notificações do GLPI: todo e-mail que o servidor manda (alertas, relatórios, convites, senha, teste) fica registrado com destinatário, assunto, origem, situação, tentativas e o motivo da falha.
- O e-mail é tentado na hora. Se o SMTP falhar, a fila tenta de novo sozinha depois de 1, 5 e 15 minutos, 1 hora e 4 horas, até o limite de tentativas (padrão 5).
- Na tela dá para filtrar por Na fila, Enviados e Com falha, buscar, ver o e-mail, enviar de novo na hora e excluir da fila.
- Em Configuração › E-mail: número de tentativas e por quantos dias a fila guarda os enviados e falhos (padrão 30; 0 = guardar tudo). A limpeza roda junto com a limpeza diária de dados.
- Segurança: e-mails com link de senha ou de confirmação de conta não mostram o conteúdo na tela, e o conteúdo é apagado assim que o e-mail sai. Anexos de relatório também são apagados depois do envio (fica só o nome). A visualização abre o e-mail numa área isolada, sem rodar script.
- Os e-mails de conta (confirmação e redefinição de senha) agora estão em português.

**Downloads**
- Um só app de suporte para Windows: o link escolhe 64 ou 32 bits sozinho pelo navegador. Ao abrir, o app pergunta se é para Instalar ou Apenas executar.
- Saíram da página o instalador PowerShell avulso e os pacotes .zip x64/x86 (que o comando de instalação já baixa sozinho). Para instalar sem clique (GPO, script), a página mostra o comando pronto para copiar, para Windows e Linux.
- A tela de login também tem um botão só para Windows.

**Menu**
- Administração: Usuários, Grupos de dispositivos, Perfis de acesso, Tags, Personalização e Atividade.
- Novo grupo Integrações com Chaves de API e Documentação da API.
- Servidor ganhou Fila de e-mails, entre Configuração e Logs.

**App de suporte**
- Corrigido: o pedido de acesso aparecia para o usuário e fechava sozinho antes de ele aceitar. Abrir o app de novo (ou o agente abrir outra cópia) fazia a cópia antiga se fechar, mesmo com o pedido na tela. Agora a cópia que está pedindo permissão (ou que acabou de abrir) não fecha.

## v1.60.0 — App de suporte sempre atualizado e Personalização aplicada na hora

**App de suporte**
- A cópia que vem com o agente (atalho da Área de Trabalho e ícone da bandeja) já era atualizada junto com o agente; nada muda nela.
- O app baixado pelo painel ("Apenas executar") agora se atualiza sozinho: ao abrir, compara a versão com a do servidor e, se estiver velho, baixa o novo do mesmo servidor e da mesma organização, troca o arquivo e reabre. O arquivo novo só entra se for do mesmo servidor e organização; qualquer falha deixa o app como está.

**Nome e logo (Personalização)**
- Salvar ou restaurar a Personalização avisa na hora os computadores online da organização. O agente refaz os atalhos, o nome em Programas e Recursos e reabre o ícone da bandeja com o nome e o logo novos. Quem estiver desligado pega a mudança ao ligar.
- O ícone agora é gravado com um nome que muda junto com o logo. Assim o Windows não continua mostrando o logo antigo guardado em cache.
- O app de suporte já lia o nome e o logo do servidor a cada abertura e continua assim.

**Correções achadas nos testes no BRA3IT002**
- O pedido de "Administrador" no visualizador usava a caixa de confirmação do navegador, que congela a aba. Se o técnico demorasse uns 15 segundos para responder, o computador achava que o visualizador tinha caído e encerrava as sessões, inclusive as de outras abas. Agora a confirmação é na própria página. Os avisos de "somente visualização" também viraram mensagens na página.
- Corrigido o erro no log do servidor quando o app antigo desconectava depois de trocar a sessão do Windows.

## v1.59.2 — Correções achadas nos testes em Linux

Testes da v1.59.1 rodados num Linux de teste (servidor, agente e app de suporte do release). O que falhou foi corrigido:

- **App de suporte no Linux fechava sozinho** ("Segmentation fault") quando o técnico saía da sessão no modo "Apenas executar". O fim do acesso fechava a conexão com a tela (X11) enquanto ainda havia um quadro sendo capturado, e às vezes duas vezes. Agora o encerramento espera o quadro e só acontece uma vez.
- **Botão "Assumir controle" nunca aparecia** na sessão aberta em "Somente visualizar": o servidor calculava, mas o campo não ia para o visualizador.
- **API `POST /api/Scripting/ExecuteCommand` sempre dava 404** depois de 30 segundos: o agente avisava o fim do comando com um dado a menos e o servidor não reconhecia.
- **Logs do app de suporte rodando como usuário comum**: sem permissão na pasta do sistema, cada linha de log virava um erro na tela. Agora usa a pasta do próprio usuário (`~/.local/state/remotely/Logs` no Linux, `%LocalAppData%\Remotely\Logs` no Windows).
- **Anexar arquivo no chat do usuário (Linux)**: sem o zenity o botão não fazia nada. Agora tenta também o kdialog (KDE) e, sem nenhum dos dois, avisa no chat que dá para arrastar o arquivo para a janela.
- Alerta e e-mail de script com erro agora em português.

## v1.59.1 — Revisão geral de segurança

**Tokens dos agentes amarrados ao computador**
- O token curto que o servidor manda junto com uma ordem (rodar script, enviar ou baixar arquivo, pacote do Deploy) agora vale só para os computadores que receberam a ordem.
- Antes, quem tivesse um token válido podia: mandar resultado de script em nome de qualquer computador (inclusive de outra organização) e disparar alertas e e-mails lá; ler scripts salvos de qualquer organização; baixar arquivos compartilhados e instaladores do Deploy de outra organização.
- Resultado de script só se liga a script, agendamento e execução da mesma organização do computador.
- Rodar script pelo painel confere que o script é da sua organização.

**Agente, app de suporte e visualizador só falam com quem é da sessão**
- O agente só manda chat, logs, avisos, resultado de comando e de envio de arquivo para a aba do painel de quem enxerga aquele computador (antes qualquer agente podia mandar mensagem para a tela de alguém de outra organização, se soubesse o ID da conexão).
- O app de suporte (que conecta sem login) só manda tela, área de transferência, avisos e pedido de consentimento para os técnicos da própria sessão.
- No visualizador, Ctrl+Alt+Del, reiniciar, trocar sessão do Windows, assumir o controle e gravar a sessão só funcionam depois que a sessão foi aceita pelo usuário. Antes dava para mandar Ctrl+Alt+Del enquanto o pedido de acesso ainda estava na tela, e uma conexão sem sessão podia enviar uma gravação para o disco do servidor.
- Agente: logs, apagar logs e Wake-on-LAN só depois de verificar o servidor, como as outras ordens.

**Usuários e administradores**
- Administrador da organização não gera mais link de nova senha para um SuperAdmin (com o link dava para entrar como ele e virar SuperAdmin). Vale no painel e na API.
- Só SuperAdmin tira ou dá o administrador de outro SuperAdmin, e a organização nunca fica sem administrador.

**Endereços públicos**
- Cadastro de computador sem login (`POST /api/Devices`, usado pelo instalador com apelido e grupo): limite de tentativas por IP, a organização precisa existir, o ID precisa ser um GUID e apelido e grupo têm tamanho máximo. Antes dava para encher o painel de qualquer organização com computadores falsos.
- Formulário público "Pedir suporte": limite de envios por IP, campos com tamanho máximo e o texto digitado vai codificado no e-mail (antes dava para pôr HTML no e-mail enviado à equipe). Texto do alerta e do e-mail traduzido.

## v1.59.0 — App de suporte novo: Instalar ou Apenas executar

**App de suporte (Windows e Linux)**
- Janela nova: código grande com botão Copiar, status da conexão, técnicos conectados (com "Pode controlar" e "Desconectar") e o endereço do suporte no topo, para o usuário ver com quem está falando.
- Ao abrir o app baixado do painel num computador sem o agente, o usuário escolhe, como no TeamViewer:
  - **Instalar neste computador**: instala o agente completo da organização (o computador entra no painel e o técnico acessa sem o usuário abrir o app). Pede administrador (UAC no Windows, janela de senha do pkexec no Linux). O instalador é baixado já com o administrador, direto do servidor, sem passar por arquivo que outro programa possa trocar. Sem pkexec, o app mostra o comando para colar no terminal.
  - **Apenas executar**: compartilha a tela só agora, sem instalar nada.
- No Linux o app não precisa mais rodar como root (sudo): roda como o usuário.

**Servidor travado no app**
- Saíram o botão de engrenagem "Trocar servidor", a janela que pedia o endereço do servidor e o `--host` da linha de comando. O servidor vem só do agente instalado (pasta que só administrador altera) ou do que o painel embute no arquivo na hora do download. Renomear o arquivo também não troca mais o servidor.
- O download sempre embute a organização (a padrão, quando o link não diz), para o "Instalar" cair na organização certa.

**Removido**
- "Cliente de suporte assistido personalizado" (enviar um Remotely_Desktop.exe próprio) e o endereço `api/custom-binaries`.
- Links de app de suporte para macOS, que apontavam para arquivos que não existem (o agente do macOS continua: inventário, scripts, terminal e deploy).

**Segurança dos instaladores**
- Windows: o pacote do agente é baixado numa pasta nova dentro de Arquivos de Programas (antes no TEMP do usuário, onde outro programa poderia trocá-lo antes da extração e rodar como SYSTEM).
- Linux: o pacote vai para uma pasta temporária nova do root (`mktemp -d`); antes era `/tmp/Remotely-Linux.zip`, nome fixo que outro usuário poderia criar antes como link ou arquivo trocado.
- macOS: o log da instalação saiu de `/tmp` e os endereços passaram a ir entre aspas.
- Downloads: os comandos de exemplo do PowerShell usavam opções que não existem (`-install`, `-supportshortcut`, `-deviceuuid`) e davam erro; corrigidos.
- Pacotes antigos e desnecessários no .NET 10 removidos do app do Windows (System.Net.Http 4.3.4 e System.Text.RegularExpressions 4.3.1).

## v1.58.2 — Ajuste da tela de organizações

- Configuração do servidor › Organizações: o botão Excluir não aparece mais na sua própria organização (o servidor já recusava; agora a tela também não oferece).

## v1.58.1 — Correções dos testes no BRA3IT002

- Drivers no Windows Update: o teste dava "Resposta inesperada do Windows Update". A saída de erro do PowerShell (avisos de progresso) vinha colada depois do resultado e estragava a leitura; agora ela é descartada, e se ainda assim falhar a mensagem mostra o começo do que o Windows respondeu.
- Janela de suporte do usuário: ao fechar depois do botão "Administrador", o app registrava um erro de "thread inválida" (fechava mesmo assim, com código de erro). Agora fecha normalmente.

## v1.58.0 — Suporte sem senha de administrador e revisão de segurança

**Atalho, ícone e suporte instantâneo sem pedir administrador (modelo AnyDesk)**
- O app de suporte abre como o próprio usuário: o atalho da área de trabalho, o ícone ao lado do relógio e o suporte instantâneo não pedem mais senha de administrador (em empresas com AD o usuário não tem). O ícone da bandeja também passa a abrir no login de quem é administrador do computador (antes o Windows bloqueava).
- Novo botão **Administrador** no visualizador, na sessão assistida de um computador com o agente: o agente (serviço SYSTEM) reabre a sessão na mesma sessão do Windows e o visualizador reconecta sozinho. A partir daí o técnico vê os pedidos do Windows (UAC) e digita a senha de administrador neles; o usuário não precisa saber senha. A janela de suporte do usuário fecha quando a sessão elevada está pronta, e a sessão continua sem pedir aceite de novo.
- O servidor confere antes de elevar: técnico logado, perfil com teclado/mouse e ações de sistema, acesso ao computador no painel, agente online, mesmo nome de computador e mesma organização. O agente confere que o processo informado é mesmo a janela de suporte numa sessão de usuário. Sem agente instalado, o botão não aparece (o usuário pode abrir o suporte com "Executar como administrador").

**Revisão de segurança e bugs**
- Limpeza de disco, destravar impressão e limpeza de temporários: arquivos só são apagados se estiverem de fato dentro da pasta limpa (conferido pelo caminho real do arquivo aberto, antes de apagar). Um usuário não consegue mais trocar uma pasta Temp, da Lixeira ou do WER por um link para o System32 e fazer o agente apagar arquivos do sistema. No Linux, /var/tmp é limpo pelo find, sem seguir links.
- Inicialização e nota de saúde: o agente não segue links do usuário nas pastas de perfil e não consulta caminhos de rede apontados por itens de inicialização (evita capturar a autenticação da conta do computador).
- "Enviar arquivo ao técnico" no Windows: a janela de escolher arquivos abre como o usuário logado, nunca como SYSTEM (pelo seletor daria para abrir um prompt de comando com poder total).
- Desinstalação: `Remotely_Agent.exe --uninstall` avisa quando não está como administrador; um computador sai da fila de desinstalação assim que recebe a ordem (reinstalar depois não faz o agente se desinstalar de novo).
- Excluir organização: o SuperAdmin não pode excluir a própria organização (a conta dele seria apagada junto).

## v1.57.0 — Nota de saúde e manutenção do Windows

Ideias adaptadas do projeto WinForge, de Guilherme Henn (github.com/guilhermehenn/winforge, GPLv3).

- **Nota de saúde (0 a 100):** novo teste "Saúde" que soma 10 etapas com pesos (discos, telas azuis, dispositivos com erro, proteção, Windows, programas desatualizados, inicialização, temporários, memória e tempo ligado). A nota aparece em destaque no Diagnóstico do computador e como selo na coluna da lista de Diagnóstico (ordenável pela nota). Cada etapa ruim traz o botão "Corrigir" quando existe reparo.
- **Telas azuis com causa provável:** o teste de Dispositivos lista as telas azuis dos últimos 90 dias (relatórios do Windows e desligamentos inesperados), com o código, o nome do erro, a causa mais provável, o que fazer e o reparo indicado.
- **Inicialização:** novo teste que lista os programas que abrem com o Windows (máquina e cada usuário, registro e pasta Inicializar), com ativar e desativar sem apagar nada e remoção apenas de itens órfãos (cujo programa não existe mais).
- **Programas desatualizados:** novo teste que consulta o winget e permite atualizar um programa ou todos de uma vez.
- **Drivers:** novo teste que procura drivers novos no Windows Update e instala todos, avisando quando é preciso reiniciar.
- **Reparos novos e melhores:** "Destravar impressão" (limpa a fila do spooler), "Limpar só o DNS", o SFC agora informa quais arquivos não conseguiu reparar (lido do CBS.log) e a limpeza também remove relatórios de erro antigos e o cache de Otimização de Entrega.
- Testes que só existem no Windows ficam ocultos em computadores Linux e macOS. Os botões "Rápidos" e o diagnóstico agendado não incluem programas e drivers, que podem levar minutos; eles rodam quando marcados.

## v1.56.0 — 2026-12-11

### Agente no Windows com cara de programa instalado
- **Aparece em Programas e Recursos** com o nome e o ícone da Personalização, a versão, quem publica e o tamanho. O botão Desinstalar fica escondido: a remoção é pelo painel ou por um administrador do computador com `Remotely_Agent.exe --uninstall`.
- **Chave própria no registro** (`HKLM\SOFTWARE\Remotely`) com pasta, versão, servidor, organização e ID do computador.
- **Atalho na área de trabalho e no menu Iniciar** (nome do produto da Personalização) que abre a janela de suporte com o código de acesso.
- **Ícone ao lado do relógio**, em todo usuário que entrar no Windows (e já na hora para quem está logado). Clicar abre a janela de suporte; o menu mostra o nome do computador.
- Os computadores já instalados ganham tudo isso ao atualizar o agente. Desinstalar (pelo painel, pelo instalador ou pela linha de comando) tira atalhos, registro, ícone e regra do firewall.

### Exclusões
- **"Excluir minha conta" saiu de Minha conta.** Só administradores excluem contas.
- **Regras para excluir usuários** (no painel e na API): ninguém exclui a si mesmo, só SuperAdmin exclui outro SuperAdmin e o último administrador não pode ser excluído. Para confirmar, é preciso digitar o e-mail da pessoa.
- **Novo: excluir uma organização inteira** (só SuperAdmin, em Configuração › Visão geral › Organizações), digitando o nome para confirmar. Apaga computadores, usuários, grupos, scripts, tags, políticas, monitoramento, histórico e personalização. Os agentes se desinstalam sozinhos: os online na hora, os desligados quando voltarem a conectar.
- **"Desinstalar agente" de um computador desligado** agora vale quando ele voltar a ligar (antes ele reaparecia na lista).

### Telas
- **Grupos de dispositivos em lista**, como Usuários e Tags, com busca.

## v1.55.1 — 2026-12-11

- **Suporte N1 agora vê os computadores sem grupo** (os recém-instalados), como o N2 e o N3. Continua sem poder mover de grupo.

## v1.55.0 — 2026-12-11

### Suporte N1, N2 e N3
- **O perfil Técnico virou três níveis prontos:**
  - **Suporte N1:** controle remoto e chat (com área de transferência e arquivos na sessão), sem Ctrl+Alt+Del. Não roda diagnósticos, reparos nem scripts e não mexe no computador.
  - **Suporte N2:** N1 mais diagnóstico e reparos, processos, serviços, eventos, arquivos, registro e contas, reiniciar, localizar e bloquear, mover de grupo e Instalar agente. Não roda scripts.
  - **Suporte N3:** N2 mais terminal, scripts e Deploy (o acesso do antigo Técnico).
- **Quem era Técnico (ou estava sem perfil) virou Suporte N3**, sem perder nada. Pessoas novas começam no Suporte N1.
- **A tabela de Perfis de acesso cobre o menu inteiro**, seção por seção (Computadores, Acesso remoto, Automação, Instalação, Administração e Servidor), com seis colunas: SuperAdmin, Administrador, N1, N2, N3 e Somente leitura. A lista de usuários filtra por "Suporte".

### Correções
- **Um link dentro da janela do computador** (ex.: "Cadastrar em Administração › Tags") trocava a página por baixo, mas a janela continuava aberta. Agora a janela fecha ao mudar de página.

## v1.54.0 — 2026-12-11

### Perfis prontos
- **Quatro perfis prontos: SuperAdmin, Administrador, Técnico e Somente leitura.** Técnico e Somente leitura existem em toda organização, com permissões fixas e sem poder excluir. Para um meio-termo, use **Duplicar** e ajuste.
- **Administração › Perfis de acesso mostra uma tabela do que cada perfil pode fazer**, com quantas pessoas há em cada um.
- **No cadastro do usuário, um campo "Perfil" só** substitui a chave de administrador e a lista de perfis. SuperAdmin só aparece (e só muda) para quem é SuperAdmin.
- **Quem não estava em perfil nenhum passa a ser Técnico**, com o mesmo acesso de antes. A lista de usuários mostra o perfil de cada um e filtra por Administradores, Técnicos e Somente leitura.
- **Somente leitura** vê os computadores dos seus grupos, inventário, diagnósticos, monitoramento e histórico. Não conecta, não roda scripts nem diagnósticos e não muda nada. O menu esconde Controle remoto, Deploy, Políticas e Instalar agente.

### Permissões revisadas
- **Desinstalar o agente agora é só para administradores** (no menu e no servidor), assim como pôr e tirar tags.
- **Instalar agente é para quem gerencia computadores** (Técnico e acima).
- Para quem não é administrador, o menu do computador diz "Localização e bloqueio" (apagar dados continua só para administradores).

### Correções
- **A navegação entre Usuários, Perfis de acesso, Grupos de dispositivos e Atividade não trocava a tela** (só a URL). Agora cada uma é uma página própria.
- O cadastro inicial de tags podia duplicar tags quando várias partes da tela pediam o cadastro ao mesmo tempo.
- Tabela de perfis e cabeçalhos ajustados.

## v1.53.0 — 2026-12-11

### Tags com cadastro
- **Nova página Administração › Tags.** Só administradores criam, renomeiam e excluem tags, escolhendo a cor (8 opções) e uma descrição opcional. A lista mostra quantos computadores têm cada tag, com link para vê-los em Dispositivos.
- **Renomear uma tag troca o nome em todos os computadores; excluir tira a tag de todos** (com confirmação). Tudo fica registrado em Atividade.
- **Nos computadores, na ação em lote e em Instalar agente só dá para escolher tags cadastradas.** O campo busca entre elas (com a descrição) e não cria tag nova; sem resultado, mostra o link para o cadastro.
- **Por enquanto, só administradores põem ou tiram tags dos computadores.** Os demais veem as tags, mas não editam.
- **O link de instalação e o agente só aplicam tags do cadastro.** Um link mexido à mão não cria tag.
- **As tags que já estavam nos computadores entram sozinhas no cadastro** na primeira vez. As que aparecerem fora dele (pela API, por exemplo) ficam listadas na página para cadastrar ou tirar dos computadores.
- Os chips usam a cor escolhida no cadastro. Dá para abrir Dispositivos já filtrado com `?tag=Nome`.

### Administração sem abas
- **Usuários, Perfis de acesso, Grupos de dispositivos, Tags e Atividade são itens próprios no menu Administração** (antes eram abas de "Usuários e acessos"). Links antigos continuam funcionando.
- **Convites ficam dentro de Usuários.** Em Adicionar usuário, se o e-mail já tiver conta em outra organização do servidor, o painel oferece mandar o convite. Os convites pendentes aparecem abaixo da lista, com copiar link, renovar e cancelar.
- **Convite vale 7 dias** e convidar de novo troca o anterior. O convite aparece na lista mesmo quando o e-mail não sai, para copiar o link. Mensagens do aceite do convite em português.
- **O nome e o ID da organização foram para Personalização › Identidade.**
- **A Configuração › Visão geral ganhou o quadro Organizações:** usuários, administradores, grupos, computadores, tags, perfis e convites de cada organização, e o botão para escolher a organização padrão.

### Dispositivos
- **Terminal e Scripts rápidos saíram do rodapé** e viraram botões na barra, ao lado de Ações e Reparos, só no modo Cartões. Valem com computadores selecionados. O Terminal abre logo abaixo da barra (dá para aumentar a altura) e rodar um script rápido abre o Terminal com a saída.
- **Cartão menor:** as tags ficam na linha do usuário (sem a linha vazia que sobrava) e CPU, memória e disco ficam lado a lado.

## v1.52.0 — 2026-12-11

### Tags
- **Tags viraram "chips" coloridos.** A cor vem do nome, então cada tag tem sempre a mesma cor. Aparecem nos cartões de dispositivo (numa linha própria, sem desalinhar os cartões), no Inventário e no topo da janela do computador.
- **Clicar numa tag filtra a lista** para mostrar só os computadores com ela.
- **Editor novo no lugar do texto separado por vírgula.**
  - Enter ou vírgula adiciona a tag e o X tira.
  - Backspace no campo vazio tira a última.
  - As sugestões mostram as tags que já existem e em quantos computadores estão, e a grafia é aproveitada ("financeiro" vira "Financeiro").
- **Tags em lote:** Ações › Tags põe e tira tags de todos os selecionados de uma vez. As outras tags de cada um ficam como estão, e a mudança vai para a Atividade.
- **Limpeza automática:** repetidas (sem diferenciar maiúsculas), espaços sobrando e tamanho limitado (30 caracteres por tag, 200 no total).

### Instalar agente
- **Já instalar organizado.** Escolha o grupo e as tags na página, e os comandos de Windows, Linux e macOS mudam sozinhos.
  - O PowerShell continua no formato `irm '…'|iex`, agora com `?grupo=…&tags=…` no link.
  - O computador entra no painel já no grupo e com as tags.
  - O grupo só vale se o computador ainda não estiver em um grupo, para que reinstalar não tire de onde ele está. As tags somam às que ele já tem.
  - O script do Windows também aceita `-DeviceGroupId` e `-Tags`.
- **macOS no lugar do Manjaro.** Tem a escolha Apple Silicon ou Intel e usa curl, porque o Mac não traz wget. O cartão avisa que o controle remoto da tela ainda não funciona no Mac.
  - O link antigo do Manjaro continua funcionando.
  - No Mac, a mensagem de "controle remoto não disponível" agora está em português.
- Ubuntu passou a se chamar "Ubuntu e Debian", porque usa apt. Os comandos de Linux e Mac rodam o script com `bash`.

### Terminal e Scripts rápidos (Dispositivos)
- **Os dois botões da barra de baixo agora são iguais** e mostram quantos computadores estão selecionados.
- **Terminal:**
  - linguagem escolhida por botões (PowerShell 7, Windows PowerShell, CMD, Bash), cada um com uma explicação;
  - indica em quantos computadores o comando vai rodar;
  - tem botões Limpar, Ajuda, Fechar e Executar, e um prompt que muda com a linguagem;
  - mostra um exemplo quando a saída está vazia.
  - Sem computador selecionado, o campo avisa o que fazer.
- **Scripts rápidos** virou um menu: lista os scripts marcados como rápidos com um clique para rodar e tem o atalho para a Biblioteca. Antes era uma janela com uma lista de seleção, e sem nenhum script aparecia só um aviso.

## v1.51.0 — 2026-12-11

### Teclado no controle remoto (Windows)
- **Letras, números, acentos e símbolos agora são enviados como texto.** Chegam exatamente como o técnico digitou: maiúscula, ç, ã, AltGr. O layout do teclado do computador remoto não interfere. Antes, a letra só saía maiúscula se o Shift chegasse como tecla separada. No teste no BRA3IT001, "Teste ABC" chegou como "teste abc". O Caps Lock já funcionava.
- **Atalhos continuam como teclas.** Com Ctrl, Alt ou Win seguro, a tecla vai como tecla mesmo, para Ctrl+C, Alt+Tab e outros funcionarem.
- **Ctrl e Alt "esquecidos" são enviados.** Se a letra chega dizendo que Ctrl ou Alt estava pressionado, mas a tecla em si não chegou, o visualizador manda e solta junto com a letra. Isso acontece, por exemplo, quando a janela volta ao foco com Ctrl já seguro. No teste, Ctrl+A chegou como "a".

### Suporte instantâneo
- **O técnico vê o nome de quem está no computador**, mesmo sem o computador cadastrado no painel. O app do cliente informa o login e o nome completo, quando o Windows (conta de domínio ou Microsoft) ou o Linux fornecem. O nome aparece na barra do controle remoto e no chat, como nos computadores do painel.

## v1.50.0 — 2026-12-11

### Janela do computador
- **Eventos** e **Localização** agora buscam sozinhos ao abrir a aba, como Processos, Serviços, Arquivos, Registro e Contas.
  - Eventos traz as últimas 24 h do log do Sistema.
  - Localização pede a posição atual quando o computador está online e a última posição tem mais de 2 minutos. Ao abrir a aba, só aparece aviso se houver algo a dizer.
  - O botão das duas abas passou a ser "Atualizar", como nas outras.

### Controle remoto
- O vídeo H.264 deixou de ser "experimental". Ele já funciona nas máquinas reais (Intel Quick Sync, 30 FPS) e, se não der certo, volta sozinho para JPEG. Continua sendo uma opção do técnico, desligada por padrão.

### Computador do usuário
- No pedido de acesso, o aviso "Sem resposta, o acesso será permitido em…" ficou centralizado.

### Telas de conta no visual novo
- **Entrar, Esqueci a senha, Criar senha nova, Conta bloqueada, Acesso negado, Verificação em duas etapas e as confirmações**:
  - cabeçalho com ícone;
  - campos com o rótulo em cima, em vez do texto que flutuava dentro do campo;
  - botões com ícone;
  - link para voltar ao login em todas;
  - textos mais claros, como "Conta bloqueada por enquanto" com a explicação do motivo, e "Link inválido ou vencido" com o botão para pedir um novo.
- **Minha conta › E-mail, Senha, Verificação em duas etapas e Dados pessoais** seguem o mesmo padrão da página Perfil: cabeçalho com ícone, seções, campos lado a lado e a barra de salvar.
  - E-mail mostra o endereço atual com o selo "Confirmado" ou "Não confirmado".
  - Verificação em duas etapas mostra se está ativa ou desligada e lista as opções, cada uma com o que faz.
  - Configurar o app autenticador ficou em três passos numerados, com o QR Code e a chave lado a lado.
  - Os códigos de recuperação aparecem em grade, com o botão "Copiar códigos".
  - Desativar, trocar chave, gerar códigos e excluir conta pedem confirmação com o botão Cancelar ao lado.

## v1.49.0 — 2026-12-10

### Chat e painel no computador do usuário
- A janela do chat agora tem o mesmo visual do painel "Ajudando você agora": cartão branco, borda índigo clara, cantos arredondados, sem a barra de título do sistema. Antes era escura e o painel era claro.
- O chat fica encaixado no painel: mesma largura, mesma borda direita, logo acima dele, com a altura que couber na tela (entre 300 e 520 px). Antes ele podia ficar por cima do painel.
- O chat acompanha o painel quando ele muda de lugar ou de tamanho (aparece a confirmação, é recolhido na lateral, o usuário arrasta). Se o usuário arrastar o chat pelo cabeçalho, ele fica onde foi deixado até ser ocultado.
- A borda de cima do chat muda a altura. No chat avulso há também os botões Minimizar e Fechar.
- Com o chat aberto, mensagem nova não repete mais o texto no painel (o que fazia o painel crescer por cima do chat): só aparece o número no botão Chat.

### Técnico vê quem está logado no computador
- Na barra do controle remoto, ao lado do tempo de sessão, aparece o nome de quem está logado no computador. Passando o mouse, aparece também o login.
- O chat do técnico mostra "Chat · Michael Silva" e, embaixo, "ums112 · logado em BRA3IT001". As mensagens do usuário vêm com o nome dele, em vez de "Usuário".
- O nome segue o formato escolhido em Configuração, igual aos cartões de dispositivo.

### Conformidade da interface
- **Cartões de dispositivo** com as mesmas linhas em todos:
  - status;
  - grupo, sempre à direita: o nome do grupo ou "Sem grupo";
  - usuário logado, ou "Ninguém logado";
  - métricas;
  - botões.
  - Os cartões de uma linha têm a mesma altura e os botões ficam alinhados embaixo. Antes, o selo "Sem grupo" empurrava o usuário para outra linha e desalinhava tudo.
- **Ações e Reparos** agora têm o mesmo botão e o mesmo menu, com o número de selecionados nos dois.
- **Menus suspensos com um padrão só**:
  - vale para Ações, Reparos, Enviar ▾, Adicionar à biblioteca, + Passo, Exportar e Mais (Logs);
  - cada item tem ícone, título e uma linha de explicação, e os itens perigosos ficam em vermelho.
  - Adicionar à biblioteca, + Passo e Mais (Logs) eram menus próprios, que não fechavam ao clicar fora.
- **Abas de página iguais em todo o painel.** Usuários e acessos e Personalização usavam botões preenchidos. Agora usam o mesmo sublinhado das abas de Deploy, Monitoramento e da janela do computador.
- **Botões do topo seguem a mesma regra.** "Atualizar" é sempre secundário, e a ação de criar é a principal: Adicionar dispositivo, Nova implantação, Nova chave. Em Dispositivos e no Painel estava invertido.
- **Filtro de grupo na mesma ordem.** No Painel, "Sem grupo" agora vem logo depois de "Todos os grupos", como em Dispositivos.
- **Menus sempre fecham ao clicar fora e com Esc.** Antes, um menu podia ficar preso aberto quando a tela se redesenhava com ele aberto (aconteceu com o Enviar ▾ da biblioteca).

## v1.48.1 — 2026-12-10

Revisão da v1.48.0, para não perder segurança nem recursos com a troca de dependências.

### Segurança
- O cliente de desktop não aceita mais "arquivos de resposta" na linha de comando. O System.CommandLine trocava qualquer argumento iniciado por `@` pelo conteúdo de um arquivo. Com isso, um valor vindo do servidor (como o nome do técnico) podia virar parâmetros novos, por exemplo um `--host` diferente. A versão beta antiga também fazia isso.

### Correções
- Cliente de desktop: a 1.48.0 passou a encerrar o processo em qualquer falha durante a partida, o que podia derrubar uma sessão já aberta (por exemplo, numa reconexão após troca de área de trabalho). Voltou o comportamento da 1.47: o processo segue e se encerra pelos caminhos normais. Agora o erro também fica registrado no log, o que não acontecia antes.
- Quando o servidor recusa a sessão (ID inexistente ou chave errada), o cliente registra o motivo e se encerra, em vez de ficar parado conectado sem fazer nada.
- Pacotes do agente para Windows voltaram ao tamanho normal (cerca de 21 MB a menos cada um). O SkiaSharp 3 trazia o arquivo de símbolos `libSkiaSharp.pdb`, de 84 MB, que não serve para o cliente.
- PRs do Dependabot não tentam mais publicar o pacote de prévia: o token deles é só leitura, então o PR falharia e ainda sobrescreveria a prévia de teste.

## v1.48.0 — 2026-12-10

### Segurança
- O controle remoto agora **sempre exige login**. A opção "Exigir login no controle remoto" saiu de Configurações: a página /Viewer só abre para usuários autenticados ou por convite (link com código de uso único), e o hub de sessão aplica a mesma regra. Sessões autônomas continuam protegidas pela chave de acesso.
- **Dependabot** configurado (`.github/dependabot.yml`): toda segunda-feira verifica pacotes NuGet, Actions e a imagem Docker, agrupando as atualizações relacionadas.

### Dependências
- **System.CommandLine** saiu da beta de 2022 para a 2.0.16 estável. A linha de comando do cliente de desktop foi adaptada à API nova; de quebra, o parâmetro `--org-name` volta a ser lido.
- **SkiaSharp** 2.88 → 3.119.4 nos clientes de desktop (com os binários nativos de Linux da mesma versão). O servidor não usava SkiaSharp e deixou de referenciar o pacote.
- **Serilog.AspNetCore** 8.0.3 → 10.0.0 e **Swashbuckle** 9.0.6 → 10.3.1 (OpenAPI 2).
- Removidas do servidor as referências a System.CommandLine, que ele não usava.

### Correções
- Menu do botão **Enviar ▾** da Biblioteca de pacotes ficava com fundo azul-petróleo no tema claro; agora segue as cores do tema.
- O pacote de teste dos PRs mostra a versão certa (do arquivo VERSION) na ficha do servidor, em vez de "1.0.0.0".

## v1.47.0 — 2026-12-10

### Deploy: instalar ou desinstalar sempre à vista
- A escolha **Instalar | Desinstalar** do pacote saiu da etapa "O quê" e foi para o topo da etapa **Onde**. Agora aparece de qualquer jeito que se abra o assistente, inclusive pelo **Enviar** da Biblioteca, que pula direto para a etapa Onde.
- Com **Desinstalar** marcado:
  - a pergunta muda para "De quais computadores remover?";
  - os computadores onde o Deploy instalou o pacote aparecem primeiro, com o selo **instalado aqui**;
  - o botão final vira **Desinstalar agora**, em vermelho.
- Na Biblioteca, pacotes que têm desinstalação ganham o botão **Enviar ▾**, com **Instalar** e **Desinstalar**, que já abre o assistente com a ação certa.
- Na Atividade, uma instalação concluída ganha o botão **Desinstalar destes computadores**. Ele abre o assistente já em Desinstalar e com os computadores onde a instalação deu certo marcados.
- O link "crie um grupo" do seletor de computadores agora leva para Usuários e acessos › Grupos.

## v1.46.0 — 2026-12-10

### Política de senha configurável
- Nova seção **Política de senha** em Configuração do servidor › Segurança. Dá para configurar:
  - tamanho mínimo;
  - exigência de letra maiúscula, minúscula, número e símbolo;
  - proibir o e-mail ou o nome da pessoa na senha;
  - **validade** em dias;
  - **bloqueio** após N tentativas erradas, por X minutos.
- Uma prévia mostra as regras como os usuários vão ver.
- Os padrões são os mesmos que o servidor já usava: 8 caracteres com maiúscula, minúscula e número; bloqueio de 15 minutos após 5 erros.
- As telas de cadastro, troca, definição e redefinição de senha mostram as regras em vigor, e os erros aparecem em português.
- **Senha vencida:** ao abrir o painel, a pessoa é levada para "Alterar senha" com o aviso. Senhas anteriores à política começam a contar a partir do primeiro acesso depois que a validade for ligada.
- O bloqueio por tentativas passa a valer assim que a configuração é salva, sem reiniciar o servidor.

## v1.45.0 — 2026-12-10

### Um padrão só para salvar
- Nas telas de configuração, nada grava sozinho: as mudanças ficam pendentes, aparece **"Alterações não salvas"** e só valem ao clicar em **Salvar** (ou somem em **Descartar**).
- **Dados da organização**: o nome e a "organização padrão do servidor" ganharam formulário com Salvar e Descartar. Antes gravavam ao sair do campo ou ao clicar no botão.
- **Grupos de dispositivos**: as regras de aceite, tela preta, gravação e aviso saíram da lista, onde gravavam a cada clique, e foram para um painel com Salvar.
- **Administradores do servidor**: marque e desmarque, depois **Salvar administradores**.
- **Ligar/desligar** política ou regra de monitoramento direto da lista agora pede confirmação.
- **Localização do Windows** no computador: a opção vale ao clicar em "Localizar agora", e não mais ao mexer no botão.

### Computadores sem grupo e alocação
- Computador recém-instalado (sem grupo) agora **aparece para os técnicos**, para que coloquem o computador no grupo certo. Antes só administradores viam.
- Nova opção no perfil de acesso: **Ver computadores sem grupo**. Ligada por padrão; desligue para perfis que devem ver só os próprios grupos.
- Nova ação em lote **Mover para grupo** (Dispositivos › Ações), para quem tem "Gerenciar dispositivos". Quem não é administrador só move para grupos dos quais participa. Isso também passou a ser conferido ao salvar os detalhes do computador.
- O cartão do computador mostra o selo **Sem grupo**. A aba Grupos avisa quantos computadores estão sem grupo e tem um atalho para vê-los filtrados.
- Movimentações entre grupos aparecem na aba Atividade.

### Grupos e perfis mais claros
- **Grupos de dispositivos** em cartões, cada um com:
  - quantidade de computadores e de técnicos;
  - resumo das regras de acesso remoto;
  - atalho **Ver computadores**.
- O painel de cada grupo edita o nome, os **técnicos que enxergam o grupo** e as regras de acesso remoto, tudo com Salvar.
- Perfil de acesso: o item "Grupos visíveis" virou **Quais computadores enxerga**, com duas opções claras:
  - **os grupos de cada pessoa**;
  - **os grupos deste perfil**, e nesse caso os grupos aparecem travados no cadastro do usuário.
- Os usuários do perfil aparecem pelo nome.
- No cadastro do usuário, os grupos definidos pelo perfil aparecem travados, com o nome do perfil. A tela também diz se a pessoa vê os computadores sem grupo.

## v1.44.0 — 2026-12-10

### Usuários e acessos (antiga "Organização")
- A página passa a se chamar **Usuários e acessos**. As abas ficam na ordem do dia a dia: Visão geral, Usuários, Convites, Perfis de acesso, Grupos de dispositivos e Atividade.
- **Adicionar usuário**: cria a conta já na organização, com cadastro completo, administrador ou não, perfil de acesso e grupos. A pessoa recebe por e-mail um link para criar a própria senha, e o link também aparece na tela para copiar.
- **Cadastro completo do usuário**: nome, sobrenome, matrícula, cargo, departamento, telefone, celular, endereço, cidade, estado, CEP e observações. Também guarda a data de criação e o último acesso.
- **Lista de usuários nova**:
  - avatar com iniciais, cargo e contato;
  - acesso (administrador, perfil e grupos) e último acesso;
  - busca por qualquer campo e filtros (administradores, com e sem perfil, nunca entraram).
  
  Cada pessoa abre num painel lateral para editar tudo de uma vez. No celular, a lista vira cartões.
- Toda mudança de cadastro fica registrada na aba Atividade, com os campos alterados.

### Minha conta e Preferências
- **Minha conta** ganhou um cabeçalho com nome, cargo, permissões, situação da verificação em duas etapas, data de criação e último acesso. A própria pessoa edita nome, cargo, telefones e endereço. A matrícula e as observações continuam com o administrador.
- **Preferências** passou para dentro de Minha conta, no mesmo menu.
- O tema é escolhido em cartões: Igual ao servidor, Claro, Escuro e **Padrão do sistema**.
- O menu lateral mostra o nome da pessoa no lugar do e-mail.

### Tema
- Novo tema **Padrão do sistema**: acompanha o claro/escuro do Windows, macOS ou celular e muda junto com ele.
- O tema **muda na hora ao salvar**, tanto nas Preferências quanto no tema padrão do servidor, sem recarregar a página.
- Correção: quem nunca tinha escolhido um tema ficava preso no Escuro e não seguia o tema padrão do servidor.

### Configuração do servidor
- **Visão geral** com a ficha do servidor:
  - versão, máquina, sistema operacional e plataforma;
  - processadores e memória;
  - disco livre e tamanho do banco de dados;
  - tempo no ar, fuso e ambiente.
- **Gráficos de recursos** dos últimos 30 minutos, atualizados a cada 10 segundos: CPU e memória do Remotely, memória da máquina e dispositivos online.
- A seção **Geral** foi reorganizada em blocos: Aparência, Aviso para a equipe, Organizações e dados, Atualização dos agentes. O tema é escolhido em cartões e a mensagem do dia mostra uma prévia.
- No celular, os menus de seções viram uma faixa rolável.

## v1.43.0 — 2026-12-07

### API: as funções novas
Novas chamadas, todas autenticadas com a chave de API:
- **Inventário** (`GET /api/inventory`): uma linha por computador, com fabricante, modelo, série, patrimônio, sistema, processador, memória, disco e usuário. Aceita busca e filtro por grupo.
- **Programas instalados** (`GET /api/inventory/software?name=`): em quais computadores um programa está instalado.
- **Conformidade** (`GET /api/compliance`, `GET /api/compliance/{id}`): nota, situação e itens fora do padrão. Nunca devolve as senhas de recuperação do BitLocker.
- **Monitoramento** (`GET /api/monitoring/incidents`): incidentes abertos e resolvidos; dá para reconhecer um incidente pela API.
- **Deploy** (`/api/deploy`):
  - pacotes da biblioteca;
  - distribuições e a situação em cada computador;
  - **mandar** um pacote ou script para computadores ou grupos;
  - **cancelar** uma distribuição.
- **Relatórios** (`GET /api/reports/{tipo}`): inventário, conformidade, acessos remotos e incidentes, em JSON ou CSV.
- **Atividade** (`GET /api/reports/activity`): quem mudou o quê na organização.

### Chaves de API com permissões
- Cada chave tem **permissões**:
  - ler computadores;
  - alterar computadores;
  - executar e distribuir;
  - acesso remoto;
  - gerenciar a organização;
  - relatórios e atividade;
  - alertas.
  
  Sem a permissão, a API responde **403** e informa qual permissão faltou.
- **Validade** (30 dias, 90 dias, 1 ano ou sem prazo) e opção de **desativar** a chave sem apagar.
- A página mostra quem criou a chave, o último uso (com o IP), quantas vezes foi usada e a situação: ativa, desativada, vencida ou vence em breve.
- Exemplos prontos para **curl**, **PowerShell** e **n8n**, já com o endereço do servidor.
- Chaves criadas antes desta versão continuam podendo tudo e aparecem marcadas como "acesso total". Edite para limitar.
- Criar, alterar e excluir chaves entra na **Atividade** da organização.
- Scripts mandados pela API rodam em nome de quem criou a chave.

### Documentação da API
- Seções em português, na ordem do menu: Computadores, Inventário, Conformidade, Monitoramento, Deploy, Comandos, Acesso remoto, Relatórios, Organização...
- Descrição de cada chamada e de cada parâmetro, e uma explicação sobre autenticação, permissões e erros.
- As chamadas de uso interno do agente e do cliente de suporte saíram da documentação.

## v1.42.0 — 2026-12-07

### Menu lateral por categorias
- Os itens ficam em grupos: **Computadores**, **Acesso remoto**, **Automação**, **Instalação**, **Administração** e **Servidor**.
- Cada grupo abre e fecha pelo título. A escolha fica guardada na sua conta.
- O grupo da página aberta sempre aparece aberto. Recolhido, ele mostra um ponto.

### Organização em abas
- Abas **Visão geral**, **Grupos**, **Usuários**, **Perfis de acesso**, **Convites** e **Atividade**. A Visão geral mostra os dados da organização e um resumo com atalhos.
- Nova aba **Atividade**: registra quem mudou o quê, com busca, filtro por área e período, e exportação em CSV. O registro começa nesta versão e fica guardado por um ano. Entram:
  - grupos;
  - usuários e administradores;
  - perfis de acesso;
  - convites;
  - personalização;
  - configuração do servidor (só o nome das opções alteradas, nunca senhas ou tokens);
  - ações nos computadores (processos, serviços, registro, contas, modo perdido...).
- O link de redefinição de senha e o e-mail de convite agora estão em português.

### Configuração do servidor
- Uma seção por vez, escolhida no menu ao lado e agrupada em Servidor, Segurança, Acesso remoto, Integrações e Recursos. Antes era uma página única e longa.
- **Busca** pelo nome da opção. Funciona sem acento: "seguranca" acha "Segurança".
- Aviso de **alterações não salvas** e botão **Descartar**.
- Dá para abrir direto numa seção pelo endereço: `server-config?secao=email`.

### Logs do servidor
- Os logs agora aparecem como uma lista de eventos, no lugar do bloco de texto. Cada evento mostra hora, nível, origem e mensagem.
- Clique num evento para ver os detalhes, a pilha do erro e as propriedades, e para copiar.
- Contadores por nível que também servem de filtro.
- Filtros por origem e por período (última hora, hoje, 24 horas, 7 ou 30 dias, ou datas escolhidas), e busca também nos detalhes.
- Modo **Ao vivo**: busca eventos novos a cada 10 segundos.
- **Baixar o que está na tela** (.txt), além do .zip com todos os arquivos.
- O período agora vale pela hora de cada evento. Antes valia pela data do arquivo.

## v1.41.0 — 2026-12-07

### Som do computador no acesso remoto
O botão **Áudio** (menu Mais, só Windows) foi refeito. Antes o som picotava, estalava e tinha qualidade de telefone antigo.
- **Qualidade:**
  - antes: 8 bits, 16 kHz, mono;
  - agora: 16 bits compactados, 24 kHz e estéreo, em cerca de 200 kbps.
- **Sem picotar:** o navegador toca os pedaços numa fila contínua, um emendado no outro. Antes, cada pedaço tocava na hora em que chegava.
- **Sem estalos:** a conversão do som é contínua. Antes, cada pedaço era convertido separadamente.
- **Atraso controlado:**
  - começa com 0,12 s de folga para a variação da rede;
  - se o atraso passar de 0,6 s, descarta e volta a ficar perto do tempo real.
- **Silêncio não gasta rede.** Cada pacote pode ser tocado sozinho, então um pacote perdido não estraga os seguintes.
- **Cada técnico liga o seu.** Antes, com dois técnicos na sessão, um desligar o áudio desligava para os dois, e quem não tinha ligado recebia o som mesmo assim.
- **Fone ou saída de som trocada no meio da sessão:** a captura recomeça sozinha.
- Clientes antigos continuam funcionando no visualizador novo.

## v1.40.0 — 2026-12-07

### Personalização reorganizada
- A página agora tem quatro abas: **Identidade**, **Pedido de acesso**, **Durante a sessão** e **Modo perdido**. Cada aba tem a sua prévia ao lado.
- A prévia muda enquanto você digita, sem precisar sair do campo.
- Novas prévias:
  - tela de entrada do painel;
  - menu lateral;
  - janela do cliente de suporte;
  - tela do modo perdido.
- Ícone:
  - aparece na hora ao escolher a imagem;
  - mostra o tamanho e avisa se não for quadrado ou se for pequeno demais;
  - só aceita PNG de verdade;
  - ganhou o botão "Voltar ao padrão".
- Botões que inserem `{tecnico}`, `{empresa}` e `{computador}` no texto.
- Aviso de "Alterações não salvas" e botão **Descartar**.

### Correções
- **Ícone corrompido:** a imagem enviada era lida de uma vez só, mas o navegador a entrega em pedaços. Ícones acima de ~50 KB ficavam cortados e o logotipo não mudava.
- **Menu do painel:** o nome e o logotipo agora mudam assim que você salva. Antes, só depois de recarregar a página.
- **Logotipo sem ícone próprio:** a opção de usar o ícone como logotipo fica desativada até você enviar um ícone. Antes, a prévia mostrava um logotipo que o painel não usava.

### Desempenho
- As configurações do servidor ficam em memória por 30 segundos e são renovadas na hora ao salvar. Antes, eram lidas do banco a cada uso (em 51 lugares do código).

## v1.39.0 — 2026-12-07

### Personalização: chat, modo perdido e tela de entrada
- **Boas-vindas no chat:** uma mensagem que o técnico manda sozinho no chat quando a sessão começa.
  - Aceita `{tecnico}`, `{empresa}` e `{computador}`. Em branco, não manda nada.
  - Não vai em sessões sem acompanhamento com o aviso ao usuário desligado, para o chat não abrir numa sessão silenciosa.
- **Modo perdido:** mensagem e telefone que já vêm preenchidos ao ligar o modo perdido. Dá para mudar na hora; se ficarem em branco, o servidor usa os da Personalização.
- **Tela de entrada do painel:** nome e frase de destaque próprios e, se quiser, o ícone enviado como logotipo. Vale também para o menu do painel.

### Aceite automático com tempo por grupo
- Em **Organização → Grupos**, no modo "Perguntar e aceitar sozinho", cada grupo pode ter o seu tempo (de 5 a 300 segundos).
- Em branco, vale o tempo do servidor.

### Vídeo H.264
- O codificador agora chama o Media Foundation do Windows diretamente, sem a camada de COM do .NET.
  - Era essa camada que gerava o erro *"Type library is not registered (0x80131165)"*, que continuava aparecendo na v1.38.0.
- O codificador de software da Microsoft recusava o primeiro aviso de início (E_FAIL). Agora esse aviso é opcional.
- Se o codificador da placa de vídeo falhar no meio da sessão, tenta o de software da Microsoft antes de voltar ao JPEG.

### Testes em Windows de verdade
- Novo conjunto de testes que roda nas máquinas Windows do GitHub a cada atualização:
  - codificação H.264 real;
  - registro (criar, editar, renomear, exportar e apagar);
  - contas locais;
  - conformidade;
  - apagar pastas sem seguir links;
  - limpeza do termo de uso antigo.

## v1.38.0 — 2026-12-05

### Personalização: textos e cor do que o usuário vê
A página **Personalização** ganhou o que aparece no computador do usuário, com **prévia ao vivo**. Campos em branco usam o texto padrão.
- **Pedido de acesso:**
  - título e mensagem, que aceitam `{tecnico}`, `{empresa}` e `{computador}`;
  - os textos dos botões de aceitar e de recusar.
- **Contato do suporte** (ex.: "Dúvidas? Ramal 2020"): aparece no pedido de acesso e no painel da sessão.
- **Painel durante a sessão:** o texto de quando o técnico controla e de quando só vê.
- **Cor de destaque** do pedido de acesso.
- "Restaurar padrão" volta tudo ao original. Antes, ele podia falhar ao tentar zerar a chave do registro.

### Acesso remoto: **Assumir controle**
- Ao abrir em **Somente visualizar**, aparece o botão **Assumir controle**, que passa a usar o mouse e o teclado sem reconectar.
- Só aparece quando o perfil de acesso permite controlar.
- Vale só para a sua conexão: convidados que só veem continuam só vendo.

### Correções
- **Vídeo H.264:** corrigido o erro *"Type library is not registered (0x80131165)"* logo depois de ligar.
  - O codificador do Windows agora roda numa única thread própria. Antes, os objetos eram criados numa thread e usados em outra.
- **Localização:** a opção "Ligar a localização do Windows" agora fica guardada para cada computador. Antes, voltava desmarcada ao reabrir.

### Retirado: termo de uso na tela de entrada
- Saem a página e o relatório de aceites, porque isso é feito por GPO.
- Nos computadores que receberam o termo, o agente tira o aviso da tela de entrada uma vez. Avisos que vêm da GPO não são tocados.
- As tabelas do termo de uso são apagadas do banco.

## v1.37.0 — 2026-12-05

### Novo (experimental): **vídeo H.264** no acesso remoto
- No menu **Mais** do acesso remoto há a opção **Vídeo H.264 (experimental)**. Ela vem **desligada**.
- **Como funciona:**
  - Ligada, o computador (Windows) passa a mandar a tela como **vídeo H.264** em vez de imagens JPEG.
  - Usa o codificador da **placa de vídeo** (NVIDIA, Intel ou AMD), ou o do próprio Windows quando não houver.
  - O navegador mostra com o **WebCodecs** (Chrome ou Edge atualizados).
- **Vantagens:** menos banda e imagem mais fluida em vídeos, rolagem e janelas se mexendo.
- **Volta sozinho para JPEG**, com o motivo na tela, quando:
  - o computador não tem codificador (Linux ou Windows sem suporte);
  - o codificador falha;
  - o navegador não consegue mostrar o vídeo.
- Se perder um pedaço do vídeo, o navegador pede um quadro completo e a imagem se recupera sozinha.
- A escolha fica guardada no navegador do técnico.
- Experimental porque ainda precisa ser testado em mais placas de vídeo. Se a imagem ficar estranha, desligue no mesmo menu.

## v1.36.0 — 2026-12-05

### Novo: **Relatórios agendados**
- Nova página **Relatórios**, só para administradores.
- **Cinco relatórios:**
  - **Inventário de computadores:** usuário, série, modelo, sistema, memória, disco, patrimônio e mais.
  - **Conformidade de segurança:** nota de cada computador e o que está fora do padrão.
  - **Auditoria de acessos remotos:** quem acessou qual computador, quando e por quanto tempo.
  - **Incidentes do monitoramento** no período.
  - **Aceites do termo de uso** no período.
- **Quando:** todo dia, toda semana (escolhendo o dia) ou todo mês (dia 1 a 28), na hora escolhida.
- **Por e-mail:** a tabela vai no corpo do e-mail e a lista completa em **CSV anexo**.
- **Por webhook:** um POST em JSON com as colunas e as linhas. Pode ser assinado com o segredo, como no Monitoramento.
- Filtro por **grupo de computadores**.
- Os relatórios de período cobrem o tempo desde o envio anterior.
- Botões **Prévia** (as primeiras linhas na tela) e **Enviar agora**.
- Cada relatório mostra o próximo envio e o resultado do último.

### Correções
- **Aba Localização:** a coluna da direita (endereço, segurança e histórico) passava da largura da tela e criava rolagem horizontal.

## v1.35.0 — 2026-12-05

### Novo: **Apagar dados** à distância
Fica na aba **Localização** do computador, junto do bloqueio e do modo perdido. É para computador perdido, roubado ou devolvido.

**O que dá para apagar:**
- **Apagar pastas:** o Windows e os programas continuam. Você escolhe uma ou mais opções:
  - **Arquivos dos usuários:** Área de Trabalho, Documentos, Downloads, Imagens, Vídeos e Músicas de todos os perfis.
  - **Dados dos navegadores:** senhas salvas, cookies (sessões abertas) e histórico do Chrome, Edge e Firefox.
  - **Outras pastas** que você digitar (ex.: `D:\Empresa`). Pastas do sistema são recusadas.
- **Restaurar de fábrica** (Windows): apaga tudo e o Windows volta como novo, usando o mesmo recurso do Intune.
  - Tem o **modo protegido**, que continua mesmo se desligarem o computador no meio.

**Segurança:**
- **Só administradores** da organização.
- **Confirmação dupla:** a primeira mostra o que vai ser apagado; a segunda pede para **digitar o nome do computador**.
- **Computador offline:** o pedido espera e é cumprido assim que ele conectar. Dá para **cancelar** enquanto estiver esperando.
- **Histórico** na própria aba: quem pediu, quando, o que foi apagado e a resposta do computador (quantos arquivos e os erros).
- Atalhos de pasta (junções e links) são apagados sem entrar neles, então nada fora das pastas escolhidas é tocado.
- Arquivos do OneDrive não são apagados, porque a exclusão iria para a nuvem. Para cortar o acesso, bloqueie a conta no Microsoft 365.

## v1.34.0 — 2026-12-05

### Novo: **Termos de uso** na tela de entrada (Windows)
- Nova página **Termos de uso**, só para administradores, com o título, o texto e uma prévia de como fica na tela de entrada.
- O termo aparece antes de entrar no Windows, e o colaborador só segue depois de clicar em **OK**.
- **Aceite registrado:** cada entrada de um usuário depois do termo é guardada, com usuário, computador, data e versão.
  - O aceite é guardado uma vez por usuário, computador e versão.
  - Quem já estava com a sessão aberta aceita quando sair e entrar de novo.
- **Versões:** ao mudar o texto, nasce uma nova versão e todos aceitam de novo.
- Lista de computadores com a versão aplicada e quantos aceites cada um tem.
- **Exportar aceites** em CSV, para o RH ou o jurídico.
- Computadores offline recebem o termo quando voltarem.
- Se o modo perdido estiver ligado, a mensagem dele continua na tela, e o termo volta ao sair do modo perdido.

### Novos modelos de pacote: **bloquear pendrive**
- **Bloquear pendrive:** bloqueia pendrive, HD externo, celular como armazenamento e CD/DVD. Teclado, mouse e impressora continuam funcionando.
- **Pendrive só leitura:** deixa abrir arquivos do pendrive, mas não gravar nele (evita levar arquivos da empresa embora).
- Usam as mesmas chaves da política de grupo do Windows ("Acesso ao Armazenamento Removível").
- Para manter aplicado num grupo, coloque o pacote numa **Política**. Desinstalar o pacote libera de novo.

### Ajustes
- Monitoramento: o botão "Ver no mapa" não quebra mais em duas linhas.

## v1.33.0 — 2026-12-05

### Monitoramento: quatro novos tipos de regra
- **Bateria gasta:** avisa quando a bateria do notebook segura menos que X% da carga de fábrica (sugestão: 60%). Usa o último diagnóstico com o teste de bateria, que dá para agendar em Diagnóstico.
- **Software proibido instalado:** avisa quando aparece um programa da lista (ex.: AnyDesk, TeamViewer, uTorrent).
- **Software obrigatório ausente:** avisa quando falta um programa da lista (ex.: Microsoft Teams, antivírus da empresa).
  - Na lista de programas basta parte do nome ("AnyDesk" acha "AnyDesk 8.0"), e * funciona como curinga ("Microsoft 365*").
  - A conferência usa o último inventário de cada computador.
- **Fora da área no mapa (geofence):** avisa quando o computador está a mais de X km do centro escolhido.
  - O centro pode ser colado do Google Maps ou vir da última posição de um computador.
  - Dá para exigir que fique fora por um tempo mínimo antes de avisar.
- Estas regras valem também com o computador offline, porque usam os dados guardados no servidor.
- Os avisos seguem iguais aos das outras regras: no painel, por e-mail e por webhook, com lembrete e aviso de "resolvido".

## v1.32.1 — 2026-12-05

### Correções de layout em Dispositivos
- **Cartões:** os botões Conectar, Chat, Somente visualizar e "..." voltaram para uma linha só, sem a caixa em volta.
- **Inventário e Diagnóstico:** a coluna de ações voltou ao tamanho certo, sem cortar as colunas ao lado (Disco, Teste de...).
- Causa: os estilos da tela Deploy → Atividade e dos cartões do Monitoramento usavam os mesmos nomes dos botões de ação do computador. Eles ganharam nomes próprios.

### Novo: escolha de visualização no modo Cartões
- **Cartões** (como antes), **Compacto** (cartões menores, com CPU, memória e disco lado a lado) e **Lista** (uma linha por computador).
- A escolha fica guardada para cada usuário.

## v1.32.0 — 2026-12-05

### Nova aba **Conformidade**
- Mostra se o computador está no padrão de segurança, com uma **nota de 0 a 100** e a situação geral: em dia, atenção ou fora do padrão.
- Itens conferidos no Windows:
  - BitLocker no disco do sistema;
  - antivírus ligado e com as definições em dia (Central de Segurança, ou o Defender quando não houver outro);
  - firewall ligado em todos os perfis;
  - Windows Update (última atualização instalada há até 35 dias está em dia; até 60, atenção);
  - Secure Boot, TPM, controle de conta de usuário (UAC) e reinício pendente.
- No Linux: firewall (ufw ou firewalld), disco criptografado, atualizações pendentes e reinício pendente.
- O relatório é atualizado **sozinho a cada 6 horas** nos computadores online, e o botão **Verificar agora** faz na hora.

### Chaves de recuperação do **BitLocker** guardadas no servidor
- As senhas de recuperação de 48 dígitos são guardadas **criptografadas** no servidor, junto com o ID que o Windows mostra na tela de recuperação.
- O botão **Mostrar chave** aparece só para administradores. Ele pede confirmação, e cada consulta fica registrada com quem pediu.
- Chaves antigas (de protetores que não existem mais) continuam guardadas, para recuperar um disco que voltou de backup.
- Dá para desligar em **Configuração → Conformidade**. Desligado, o agente nem envia as senhas.

### Painel
- Novo gráfico **Conformidade**, com a nota média e quantos computadores estão em dia, com atenção, fora do padrão ou sem relatório.
- Os computadores fora do padrão aparecem em **Precisa de atenção**.

### Ajustes
- **Monitoramento:** o envio de alertas passou a se chamar só **Webhook**, já que funciona com qualquer sistema de automação.

## v1.31.0 — 2026-12-04

### Nova aba **Localização** (estilo MDM)
- **Localizar agora:** usa o serviço de localização do Windows (GPS, Wi-Fi ou rede celular), com a precisão em metros.
  - Opção **"Ligar a localização do Windows"**, para quando estiver desligada no computador.
  - Sem localização (Linux, ou Windows com ela desligada), mostra a **cidade aproximada pelo IP público**, deixando claro que é aproximada.
- **Mapa OpenStreetMap** com o círculo de precisão, o endereço, as coordenadas e o IP.
- Botões **Abrir no Google Maps** e OpenStreetMap.
- **Histórico** das últimas posições, com um clique para ver cada uma no mapa. São guardadas até 200 por computador.

### Novo: **Bloquear** e **Modo perdido**
- **Bloquear agora:** o computador volta para a tela de entrada (os programas continuam abertos, e é preciso a senha para voltar). No Linux, bloqueia as sessões.
- **Modo perdido** (Windows):
  - mensagem e contato na tela de entrada (por exemplo, "Se você encontrou, ligue para...");
  - opcionalmente encerra as sessões abertas;
  - a **posição é atualizada sozinha a cada 15 minutos** enquanto estiver online.
- **Sair do modo perdido** devolve a tela de entrada ao que era antes, inclusive um aviso legal que a empresa já usava.
- A janela do computador mostra **"Modo perdido"** em vermelho.

### Novo modo **Mapa** em Dispositivos
- A última posição de cada computador num mapa só: verde (online), cinza (offline) e vermelho (modo perdido).
- Lista com filtro, e cada ponto abre a aba Localização do computador.

### Configuração e privacidade
- Nova seção **Localização** em Configuração, para desligar o endereço (Nominatim/OpenStreetMap) e a posição pelo IP (ipwho.is). Desligado, nada sai do servidor para esses serviços.
- Cada consulta fica registrada com quem pediu. A tela lembra de usar só em equipamentos da empresa e de avisar os colaboradores (LGPD).
- Localizar, bloquear e o modo perdido precisam do perfil "gerenciar dispositivos".

## v1.30.0 — 2026-12-04

### Nova aba **Contas** (Windows e Linux)
- Fica na janela do computador e no menu "Mais". Precisa do perfil "gerenciar dispositivos".
- **Usando agora:** quem está logado (console ou acesso remoto), com botão para **encerrar a sessão**. Mostra também o domínio ou o grupo de trabalho.
- **Contas locais:** situação (ativa, desativada, bloqueada, administrador, conta do sistema), opções da senha e último logon.
- **Propriedades**, as mesmas do lusrmgr:
  - nome completo e descrição;
  - "deve alterar a senha no próximo logon", "não pode alterar a senha" e "a senha nunca expira" (as opções que se contradizem ficam travadas, como no Windows);
  - "conta desativada" e **administrador** (grupo Administradores, ou sudo/wheel no Linux).
- **Senha:** definir uma nova (com "pedir outra no próximo logon"), **remover a senha** (pede confirmação) e **gerar senha forte**.
- **Desbloquear** conta bloqueada por tentativas, **ativar/desativar** com um clique, **criar** e **excluir** conta.
- **Perfis guardados:** quem já entrou no computador, incluindo contas do domínio, com a pasta e o último uso.

### Segurança
- A senha vai criptografada até o agente e **não aparece em nenhum log** (nem no do servidor, nem no do agente). Ela só é enviada quando a operação precisa dela.
- Não deixa o computador sem nenhum **administrador ativo** e não exclui as contas do sistema. O agente confere de novo com a lista atual.
- No Linux, a senha vai pela entrada padrão do `chpasswd`, então não aparece na lista de processos.
- Toda alteração fica no log do servidor e do agente (quem, qual computador, o que mudou).

## v1.29.0 — 2026-12-04

### Novo: **Políticas por grupo** (menu lateral)
- Uma política diz o que os computadores de um ou mais **grupos** devem ter:
  - pacotes da biblioteca a **manter instalados** ou **manter removidos** (incluindo winget, MSI, EXE, Windows Update e configurações de registro);
  - **scripts** que rodam a cada conferência.
- **Conferência automática:** a cada 6 h, 12 h, todo dia, a cada 3 dias ou toda semana. Opcionalmente, só numa janela de horário (ex.: das 12:00 às 13:00).
- Quem **entra no grupo** depois também recebe. Computadores desligados recebem quando ligarem.
- Cada política mostra os grupos, os itens e a situação (quantos ok, com erro, executando).
- Botões **Reaplicar agora** (recria com a versão atual dos pacotes), **ligar/desligar** e **excluir**. O que já foi instalado continua nos computadores.
- Por baixo, cada item vira uma implantação "manter aplicado" com o nome da política, visível na **Atividade** do Deploy.
- Criar e mudar políticas é só para administradores da organização.

## v1.28.0 — 2026-12-04

### Deploy: winget, Windows Update e Registro
- **Novo passo "winget"** (Windows): instala, atualiza ou desinstala um programa do catálogo do winget só pelo ID (ex.: `Google.Chrome`, `7zip.7zip`), sem enviar instalador.
  - Roda como sistema, para todos os usuários e sem perguntas.
  - "Já instalado", "já na versão mais nova" e "não estava instalado" (ao desinstalar) contam como sucesso.
  - Mensagens claras para "pacote não encontrado" e "programa aberto".
  - O agente acha o winget do App Installer mesmo rodando como sistema.
- **Novas condições "Instalado (winget)" e "Não instalado pelo winget"**.
- **Novo passo "Windows Update"** (Windows): procura, baixa e instala as atualizações.
  - Escolha: só de segurança, segurança e críticas, ou todas. Drivers são opcionais.
  - Usa o próprio Windows Update (ou o WSUS, se configurado). Lista cada atualização no log.
  - Se o Windows pedir reinício, o resultado mostra "pede reinício". Para reiniciar, use o passo "Reiniciar".
- **Novo passo "Registro"** (Windows): grava um valor (texto, número, várias linhas, binário), apaga um valor ou apaga uma chave.
  - Gravar um valor que já está igual não muda nada: bom para "manter aplicado".
  - Chaves essenciais do Windows não podem ser apagadas.
- **Biblioteca → Adicionar:** novos modelos "Do catálogo winget", "Windows Update" e "Configuração no registro".
  - No modelo winget, o ID digitado em Instalar vai também para Desinstalar e vira o nome do pacote, se o nome estiver vazio.

### Segurança
- O ID e a versão do winget só aceitam letras, números, ponto, hífen, sublinhado e "+". Isso é conferido no servidor e de novo no agente: nada vira outro argumento.

## v1.27.0 — 2026-12-04

### Novo: **Monitoramento** (menu lateral)
- **Regras** (criadas por administradores) para vigiar:
  - **computador offline** há mais de X minutos;
  - **pouco espaço em disco** (abaixo de X% livre);
  - **CPU alta** e **memória alta** (acima de X% por pelo menos Y minutos);
  - **serviço parado** (ex.: Spooler, wuauserv, ssh.service). Computadores sem o serviço são ignorados.
- Cada regra vale para **todos os computadores** ou para **um grupo** e tem gravidade (informação, atenção ou crítico).
- **Como avisar**, por regra:
  - **alerta no painel** (sino), para quem tem acesso ao computador;
  - **e-mail** (um ou vários destinatários; usa o SMTP da organização);
  - **webhook** (ex.: **n8n**): POST em JSON com evento (`incident.opened`, `incident.reminder`, `incident.resolved`), regra, computador (com link) e incidente. Com segredo, o POST leva `X-Remotely-Signature: sha256=...` (HMAC do corpo);
  - **lembrete** a cada N minutos enquanto continuar e aviso de **resolvido** (opcionais).
- Botão **Enviar teste** no editor da regra e **exemplo do JSON** na tela, para montar o fluxo no n8n.
- **Incidentes:** abertos, observando (antes do tempo mínimo) e resolvidos nos últimos 14 dias. Botão **Ciente** para parar os lembretes.
- Regras prontas para começar (offline, disco, CPU, memória, serviço).

### Novo: **modo manutenção**
- Para um computador ou um grupo, por 1 hora até 1 semana, ou até alguém encerrar, com motivo.
- Enquanto vale, o monitoramento não abre incidentes nem manda avisos.
- Pelo menu **Mais → Modo manutenção...** do computador, pelo botão no incidente ou na aba **Manutenção**.
- A janela do computador mostra **"Em manutenção até..."**.

### Cuidados
- Depois que o servidor reinicia, o tempo offline volta a contar do zero: sem enxurrada de avisos ao subir o servidor.
- CPU, memória e disco chegam a cada 5 minutos. Os serviços são lidos no agente no máximo a cada 2 minutos por computador.
- Incidentes resolvidos e manutenções encerradas são apagados depois de 60 dias.

## v1.26.0 — 2026-12-04

### Nova aba **Registro** (Windows)
- Fica na janela do computador, ao lado de Arquivos, e no menu "Mais". Precisa do perfil "gerenciar dispositivos".
- **Navegar como no regedit:**
  - chaves à esquerda (com filtro e contagem de subchaves e valores), valores à direita (nome, tipo e dados);
  - trilha clicável e caminho digitado ou colado (aceita `HKLM\...`, `HKEY_LOCAL_MACHINE\...` e o `Computador\...` que o regedit copia);
  - **atalhos:** programas instalados (64 e 32 bits), Run, políticas, serviços, versão do Windows, Windows Update e perfis de usuário;
  - em HKEY_USERS, cada SID mostra a conta (ex.: `EMPRESA\maria`).
- **Buscar** nesta chave e abaixo: nomes de chaves e de valores e, se marcado, também nos dados. Clique no resultado para abrir a chave com o valor destacado.
- **Editar:**
  - criar, renomear e apagar chaves;
  - criar, editar, renomear e apagar valores dos tipos texto, texto expansível, várias linhas, DWORD, QWORD e binário;
  - números aceitam decimal ou `0x` e mostram os dois formatos, como o regedit.
- **Exportar .reg** da chave aberta (com as subchaves), pronto para importar com duplo clique.

### Segurança
- Antes de **apagar ou sobrescrever** qualquer chave ou valor, o agente guarda uma cópia `.reg` em `ProgramData\Remotely\RegistryBackups` (por 30 dias). A mensagem de sucesso mostra o arquivo.
- Raízes, o primeiro nível (ex.: `HKLM\SOFTWARE`) e chaves vitais do Windows (CurrentControlSet, Services, `SOFTWARE\Microsoft`, Policies...) **não podem ser apagadas nem renomeadas** pela tela. O servidor confere antes de enviar e o agente confere de novo.
- Toda alteração fica no log do servidor e do agente (quem, qual computador, qual chave).
- Agentes antigos pedem "Atualizar agente" antes de usar a aba.

### Correções
- Abrir um computador direto pelo link (`/device-details/...`, como nos links do Painel) dava erro 500 quando ele estava online. Agora abre normalmente.
- O Painel não calcula os números duas vezes ao abrir.

## v1.25.0 — 2026-12-04

### Novo: **Painel** (a primeira tela depois do login)
- **Números do parque em cartões clicáveis:**
  - computadores e % online;
  - offline há mais de 7 dias;
  - disco quase cheio (menos de 10% livre);
  - agente desatualizado;
  - implantações com erro (e quantas estão em andamento);
  - acessos remotos hoje.
- **Gráficos** (feitos em SVG, sem biblioteca externa):
  - **Situação agora:** rosca com online, offline há menos de 1 dia, de 1 a 7 dias e há mais de 7 dias.
  - **Sistemas operacionais** e **tipo de equipamento** em barras (ex.: "Windows 11", "Windows Server 2022", "Ubuntu 24.04").
  - **Acessos remotos por dia** e **implantações por dia** (concluídas × com erro) nos últimos 14 dias.
  - **Maior uso de CPU**, **maior uso de memória** e **discos mais cheios**, com cor por nível (verde, amarelo, vermelho).
- **Precisa de atenção:** lista de computadores com disco crítico, offline há mais de 30 dias ou agente desatualizado, com link direto para cada um.
- **Alertas recentes** dos computadores.
- **Filtro por grupo** (ou "Sem grupo"). A tela se atualiza sozinha a cada minuto.

### Navegação
- O menu ganhou **Painel** no topo. **Dispositivos** agora fica em `/devices`, com os mesmos modos Cartões, Inventário e Diagnóstico.

## v1.24.0 — 2026-12-04

### "Scripts" agora é **Deploy**, mais simples de usar
- **Duas abas em vez de cinco:**
  - **Atividade:** o que está rodando, o que deu erro, o que está agendado e o que terminou.
  - **Biblioteca:** scripts e pacotes juntos.
  - O botão **Nova implantação** fica no topo.
- **Atividade:**
  - Cartões de resumo clicáveis (em andamento, com erro, agendadas, concluídas), filtros e busca.
  - Cada implantação mostra barra de progresso, "8 de 10 ok · 2 com erro" e quando roda.
  - Clique para abrir o **painel lateral**:
    - resumo em linguagem simples (quando, onde, se falhar);
    - ações: tentar de novo os com erro, executar de novo em todos, pausar, cancelar;
    - cada computador com o log. Se só um falhou, o log dele já abre.
  - A tela se atualiza sozinha.
- **Nova implantação** em quatro passos: **O quê → Onde → Quando → Revisar**.
  - **O quê:** um item da biblioteca (pacote: instalar ou desinstalar) ou um **comando rápido** digitado na hora.
  - **Onde:** computadores e grupos. Mostra quantos estão online e avisa quem não é do sistema certo.
  - **Quando:** agora, numa data ou **repetir** (de hora em hora, todo dia, toda semana, todo mês). Em "Mais opções": tentativas, horário permitido, manter aplicado e data final.
  - **Revisar:** uma frase com o resumo antes de enviar.
- **Biblioteca:**
  - Filtro Tudo / Scripts / Pacotes, busca por nome ou pasta e "só os meus".
  - Botões **Enviar**, **Duplicar** e **Excluir** em cada item. "Adicionar à biblioteca" cria script ou pacote (MSI, EXE, Linux ou em branco).
  - **Editor de script:** nome, linguagem (mostra em que sistema roda), código grande, pasta, "visível para a equipe", "atalho no Terminal" e o que fazer se der erro (alerta e e-mail).
  - **Editor de pacote** em 4 seções numeradas: Programa, Arquivos (**arraste o instalador**), Instalar e Desinstalar (opcional).
    - Condições escritas como "Só executa se… / Se não: pular, parar ou só avisar".
    - Passos com opções técnicas recolhidas.
    - Um quadro lateral mostra o que **falta** ou que está **pronto**.
- **Um motor só:** scripts enviados ou agendados agora usam o mesmo motor dos pacotes. Ganham tentativas, horário permitido, situação por computador com log e um histórico único.
  - Os **agendamentos de script antigos são convertidos sozinhos** em implantações repetidas, com o mesmo script, computadores, grupos e frequência.
  - Terminal, scripts rápidos e API continuam como antes.
  - Alerta e e-mail "se der erro" do script valem também nas implantações.
- Os textos e o registro de cada computador usam os mesmos termos da tela: **condições** e **passos**.
- No menu, **Scripts** virou **Deploy** e **Implantar** virou **Instalar agente**. Na janela do computador, a aba **Deploy** mostra as implantações dele.

## v1.23.0 — 2026-12-04

### Distribuição de software (Scripts › Pacotes e Distribuições)
Inspirada no deploy do GLPI Inventory, aproveitando a conexão em tempo real do Remotely.

- **Pacotes** com arquivos, **verificações** e **ações**, separados em **Instalação** e **Desinstalação**.
  - **Arquivos:** envio ao servidor (até 4 GB, com SHA-256) ou **link** externo. O computador baixa com **retomada** e confere o hash. Fica num cache local, e reaplicar não baixa de novo. A desinstalação só baixa os arquivos que usa.
  - **Verificações** (antes de baixar): software instalado ou não (com versão mínima), arquivo ou pasta existe, tamanho, hash, espaço livre, chave ou valor do registro (Windows) e script que retorna sucesso. Cada uma decide o que fazer se não for atendida: **pular** (nada a fazer), **parar com erro** ou **avisar e continuar**.
  - **Ações** em ordem, como SYSTEM/root, na pasta do pacote:
    - script (Windows PowerShell, PowerShell 7, CMD, Bash);
    - instalar MSI (silencioso, com log do MSI no erro);
    - executar instalador;
    - extrair .zip;
    - copiar, mover, excluir e criar pasta;
    - reiniciar.
  - Cada ação aceita códigos de sucesso (ex.: 0, 3010), texto esperado ou proibido na saída, tempo limite e "se falhar: parar ou continuar".
  - **Modelos** para começar: MSI, EXE, só script e pacote Linux. Um script da **biblioteca** pode ser usado como ação.
- **Distribuições:** um pacote (instalar ou desinstalar) para computadores e **grupos**. Grupos incluem quem entrar depois.
  - Início agendado, data final e **janela de horário** (ex.: 19:00–07:00).
  - **Tentativas** com intervalo.
  - **Manter aplicado:** reaplica de tempos em tempos e as verificações pulam quem já está certo.
  - Computador offline recebe assim que conecta.
  - Distribuição só com computadores escolhidos (sem grupos e sem "Manter aplicado") fica **Encerrada** quando todos terminam. "Tentar de novo" reabre.
- **Situação por computador**, atualizada sozinha:
  - situações: aguardando, enviado, baixando, verificando, executando, concluído, não necessário, erro, nova tentativa, cancelado, incompatível e não executado;
  - **log passo a passo** com a saída dos comandos;
  - aviso de reinício pendente.
  - Ações: pausar, retomar, cancelar (interrompe quem está executando), tentar de novo os com erro ou um computador só.
- Na janela do computador, a aba **Scripts** mostra os **pacotes** distribuídos para ele, com o log.
- Resultados de execuções que terminaram sem conexão ficam guardados no computador e são enviados quando ele reconectar.
- Precisa do agente desta versão. Computadores com agente antigo ficam aguardando, com o aviso para atualizar.

## v1.22.1 — 2026-12-04

### Controle remoto
- **Corrigido:** se o técnico clicava em conectar e fechava a janela antes de o usuário aceitar, a sessão abria do lado do usuário (aparecendo como conectada) sem ninguém do outro lado. Agora:
  - o pedido de aceite some da tela do usuário assim que o técnico fecha a janela;
  - se o usuário aceitar no mesmo instante, a sessão não começa;
  - no modo assistido (ID de 9 dígitos), quem aceitar depois que o técnico saiu vê o aviso "já fechou o pedido de conexão".
- Precisa do agente desta versão para fechar o pedido na tela do usuário; o servidor já bloqueia a sessão fantasma mesmo com agentes antigos.

### Tela de Dispositivos
- A janela do computador fica centralizada na área de conteúdo (ao lado do menu lateral), em qualquer largura de tela.
- O menu **Mais** da janela do computador não repete mais Diagnóstico, Processos, Serviços, Eventos e Arquivos, que já estão nas abas. Nos cartões e nas linhas da lista os atalhos continuam.

## v1.22.0 — 2026-12-03

### Arquivos
- Nova aba **Arquivos** na janela do computador (e no menu **...**): navegue nas pastas como no Explorador.
- **Locais** à esquerda: unidades (com espaço livre), pastas dos usuários (Área de Trabalho, Downloads, Documentos) e, no Linux, raiz, /home, /tmp e /var/log.
- Barra de caminho clicável; clique nela para digitar um caminho. Botões para subir uma pasta e copiar o caminho.
- **Baixar** arquivos para o seu computador; **pastas vêm compactadas em .zip** (arquivos em uso ficam de fora, com um aviso dentro do .zip). Limite de 100 MB por download.
- **Enviar para cá**: manda arquivos do seu computador direto para a pasta aberta.
- **Nova pasta**, **Renomear** e **Excluir** (vários de uma vez, com confirmação; não vai para a lixeira). Raízes de unidade não podem ser renomeadas nem excluídas, e atalhos (links) são apagados sem tocar no destino.
- Filtro por nome, ordenação por nome, tamanho ou data, e opção **Mostrar ocultos**.
- Permissão: a mesma do **Enviar arquivo** (gerenciar dispositivos). Cada criação, renomeação, exclusão e download fica no log do servidor com usuário e computador.
- O arquivo baixado passa a pertencer à organização de quem pediu: ninguém de outra organização consegue abri-lo.
- Precisa do agente desta versão: em agentes antigos a aba pede para **Atualizar agente**.

### Ajustes na tela de Dispositivos
- O menu **...** não é mais cortado embaixo da tela.
- **Esc** fecha o menu **...**.
- A coluna de ações do Inventário e do Diagnóstico fica fixa à direita, visível mesmo em tabelas largas.
- Com um só computador na lista, a janela não mostra mais as setas anterior/próximo.
- Na janela do computador, as abas ficam sempre à vista; só o conteúdo rola.
- O seletor de itens por página não sobrepõe mais o número.

### Testes antes de publicar
- Cada pull request agora gera uma **prévia do servidor** (pré-lançamento "preview", com o agente Linux da mesma versão), para testar antes de juntar na master.

## v1.21.0 — 2026-12-03

### Uma tela de Dispositivos com três modos
- **Cartões**, **Inventário** e **Diagnóstico** viraram modos da mesma tela, com seletor no topo (os itens do menu lateral continuam levando a cada modo).
- **Busca, grupo e status são os mesmos nos três modos** e continuam valendo ao trocar de modo. Novo filtro **Sem grupo** também no Inventário e no Diagnóstico.
- **A seleção também é a mesma:** marque computadores nos cartões e passe ao Diagnóstico com eles já marcados (o resumo avisa quando algum selecionado está escondido pelos filtros).
- **Um único menu "Ações"** para os selecionados, igual nos três modos: testes rápidos, teste completo, escolher testes, cancelar em andamento, reparos, atualizar inventário, ligar, reiniciar, desligar e atualizar agente.
- O **Terminal** e os scripts rápidos ficam disponíveis nos três modos.

### Janela do computador
- Clicar num computador (cartão ou linha) abre uma **janela grande por cima da lista**, em vez de expandir o cartão no meio da tela.
- Cabeçalho fixo com status, usuário, sistema, grupo e IP, e os botões **Controle remoto**, **Somente visualizar**, **Chat** e **Mais**.
- Abas: Resumo (identificação e dados do computador), Inventário, Diagnóstico, Eventos, Processos, Serviços, Scripts e Logs do agente.
- Setas **anterior/próximo** (ou Alt+← / Alt+→) passam ao computador seguinte da lista sem fechar e mantendo a aba; **Esc** fecha.
- Do Inventário a janela abre na aba Inventário; do Diagnóstico, na aba Diagnóstico.
- A página de detalhes (abrir em nova aba) mostra exatamente o mesmo conteúdo.

### Menu "..." em todo lugar
- O menu **...** de cada computador agora aparece também nas linhas do Inventário e do Diagnóstico, além dos cartões e da janela: abrir, abrir em nova aba, terminal, scripts rápidos, diagnóstico, processos, serviços, eventos, enviar arquivo, reiniciar, desligar ou ligar, atualizar e desinstalar o agente.

## v1.20.0 — 2026-12-03

### Processos
- Nova aba **Processos** na página do computador (e no menu **Mais** do card): o que está rodando agora, como no Gerenciador de Tarefas.
- CPU medida na hora (durante um segundo), memória em uso, usuário dono do processo, caminho do programa e quando começou.
- Ordene por nome, PID, usuário, CPU ou memória; busque por nome, usuário, caminho ou PID; ligue **Atualizar sozinho** para recarregar a cada 5 segundos.
- **Encerrar** um processo, ou encerrar junto com os que ele abriu, sempre com confirmação. Se o número do processo já tiver sido reaproveitado por outro programa, nada é encerrado.
- Processos essenciais (que derrubam o Windows ou a sessão, como csrss, lsass, winlogon) e o próprio agente aparecem com um escudo e não podem ser encerrados por aqui.

### Serviços
- Nova aba **Serviços**: serviços do Windows (como no services.msc) e do systemd no Linux.
- Estado, tipo de início, conta, descrição e caminho de cada serviço; filtros **Em execução**, **Parados** e **Automáticos parados** (os que deveriam estar rodando e não estão).
- **Iniciar**, **Parar** e **Reiniciar**, com confirmação para parar e reiniciar.
- Mudar o tipo de início: Automático, Automático (atraso), Manual ou Desativado no Windows; no Linux, Automático (enable), Manual (disable) ou Desativado (mask).
- O serviço do agente fica protegido.

### Permissões e registro
- Valem as mesmas permissões das abas Eventos e Diagnóstico: perfis que podem **gerenciar dispositivos** ou **executar reparos**.
- Cada ação (encerrar processo, parar serviço, mudar início) fica registrada no log do servidor e no log do agente com quem pediu.
- Computadores com agente antigo mostram o aviso para usar **Atualizar agente** (o servidor já atualiza os agentes sozinho).

### Correções
- Um perfil só com "executar reparos" via um aviso falso de "sem permissão" ao abrir a aba Eventos.

## v1.19.0 — 2026-12-03

Versão de arrumação: o código foi reorganizado para ter um só caminho para cada coisa, o que estava morto saiu e vários erros apareceram (e foram corrigidos) no caminho. Nada muda no jeito de usar.

### Segurança
- **Início do acesso remoto por um só caminho.** Painel, "Reconectar" do visualizador e API agora passam pelas mesmas regras. Antes, o acesso aberto pela API pulava o aceite do usuário, a tela preta, a gravação e o perfil do técnico.
- O app do computador só entra numa sessão se apresentar a **chave gerada pelo servidor** para ela.
- Acesso aberto por chave de API aparece como "API" no aviso e no pedido de aceite do usuário.
- Trocar de sessão do Windows durante o acesso não tira mais o **"somente visualizar"**.
- **API:** a organização de quem chama fica guardada no servidor durante a requisição, não num cabeçalho que o cliente poderia enviar. Chave de API e regra de 2FA verificadas num lugar só.
- **Quem vê qual computador:** uma regra só para lista, alertas e atualizações ao vivo. Antes, avisos podiam chegar a quem não tinha acesso ao computador. Computadores sem grupo ficam só para administradores.
- Configurações e perfis de acesso **falham fechados**: se o banco não responder, nada é liberado por engano.
- No Linux, a chave da sessão não aparece mais na linha de comando (visível para outros programas); vai por variável de ambiente, como no Windows (requer sudo 1.8.21 ou mais novo, presente desde o Ubuntu 18.04).
- Logs não gravam mais a chave de acesso das sessões.
- As permissões de cada sessão não ficam mais guardadas no navegador do técnico; cada acesso usa as que o servidor envia.
- Exportar eventos em CSV agora protege contra fórmulas, como os outros relatórios.

### Correções
- **Scripts agendados voltam a rodar** (não eram enviados aos computadores).
- Wake-on-LAN por grupo acordava só pelo primeiro grupo encontrado.
- Retenção zero ou negativa apagava todos os arquivos compartilhados e gravações; agora significa "manter para sempre" (a tela explica).
- No Linux, reabrir o app durante o acesso (troca de usuário, por exemplo) volta a avisar o visualizador.
- Cartão expandido não atualizava online/offline.
- Duas abas do painel abertas atrapalhavam a atualização da lista uma da outra.
- E-mail de erro de script mostrava o grupo do computador sempre vazio.
- Relatório de diagnóstico exportado dizia "Info" onde a tela dizia "Cancelado".
- Tamanhos de disco perdiam as casas decimais.
- Agente que reconectava rápido podia ser marcado como offline.

### Por dentro
- Busca de dispositivos igual em Dispositivos, Inventário e Diagnóstico (todas ignoram acentos e espaços nas pontas).
- Textos e ícones do diagnóstico num lugar só.
- Nomes combinados entre servidor, agente, app e visualizador (chat, ações de energia, pacotes, limites) ficam num arquivo compartilhado, com teste que confere o lado do visualizador.
- Um atualizador do agente para Windows, Linux e macOS.
- Removidos arquivos e códigos sem uso (pipeline antigo, projetos e telas que nada usava, funções mortas).
- Testes revistos: deixam de travar detalhes internos e passam a cobrir os erros corrigidos.

## v1.18.2 — 2026-12-03

### Agente atualiza sozinho
- **O servidor decide quando atualizar, pela versão.** Agente que conecta (ou reconecta) numa versão mais antiga que a deste servidor recebe na hora o comando para se atualizar, e o servidor confere de novo a cada 10 minutos. Funciona também com os agentes já instalados, sem precisar mexer em cada máquina.
- Espera a sessão de acesso terminar antes de atualizar (a atualização fecha o app de acesso). Se a tentativa falhar, tenta de novo depois de 1 hora (antes eram 24 horas).
- Antes, cada agente decidia sozinho comparando a "etiqueta" do arquivo no servidor a cada 6 horas: atrás de proxy ou depois de uma falha, a máquina podia ficar dias desatualizada mesmo aparecendo "Agente desatualizado" no painel.
- Nova opção **Atualizar agentes sozinho** em Configuração do servidor (ligada por padrão).

### Botão para forçar
- **Atualizar agente** no menu de cada computador (também conserta uma instalação com problema, reinstalando a versão atual).
- A etiqueta **Agente desatualizado** do card agora é clicável e atualiza na hora.
- "Atualizar todos" na Configuração do servidor passa pelo mesmo caminho e diz quantos foram atualizados.

### Correções
- Ao reconectar sozinho, o agente se registrava sem dizer que tem o chat novo, e o painel voltava ao chat só de texto.
- Macs com Apple Silicon não conseguiam baixar a atualização.
- O instalador do Manjaro tinha um erro de sintaxe justamente no modo de atualização.
- Os instaladores não abortam mais quando o proxy esconde a "etiqueta" (ETag) do arquivo.
- O antigo "reinstalar agentes" apagava os computadores da lista depois de mandar reinstalar.

## v1.18.1 — 2026-11-27

### Chat igual nos dois lados
- A janela do chat no computador do usuário ficou **igual à do visualizador**: mesmo tema escuro, mesmas cores e os mesmos ícones (emoji, clipe, enviar, tipos de arquivo, baixar, ✓✓ de leitura), emojis em abas (Rostos, Gestos, TI, Trabalho), links clicáveis, miniatura das imagens antes de enviar, aviso "Solte para anexar" ao arrastar e **Ctrl+V** para colar arquivos copiados no Explorador.
- Links da conversa abrem no navegador **como o usuário logado**, nunca como SYSTEM.

### Chat ligado ao painel da sessão
- O botão **Chat** do painel abre e oculta a conversa e fica destacado enquanto ela está aberta.
- A janela do chat abre **logo acima do painel** (ou ao lado da aba, se o painel estiver recolhido).
- Mensagem nova com o chat fechado aparece no painel ("Fulano: texto" + Responder); "digitando..." também.
- Clicar na aba recolhida com mensagem nova mostra o painel e já abre a conversa.
- O chat avulso (fora da sessão) abre no canto inferior direito, no mesmo lugar do painel.

## v1.18.0 — 2026-11-27

### Chat novo
- **Chat dentro da sessão de acesso.** Botão **Chat** na barra do visualizador, com contador de mensagens não lidas, e botão **Chat** no painel da sessão na tela do usuário. Vai pelo mesmo canal da tela, então funciona durante o acesso (o chat antigo rodava num programa separado e não conversava com a sessão).
- **Como os apps de mensagem de hoje:** balões, horário, **emojis** (seletor com rostos, gestos, TI e trabalho), mensagem só com emoji em tamanho grande, links clicáveis, "**digitando...**" e confirmação de **leitura** (✓✓ azul).
- **Imagens e documentos** nos dois sentidos, até 25 MB cada e 10 por mensagem. No visualizador: clipe, **colar** (Ctrl+V no campo do chat) ou **arrastar** para o chat. Imagens aparecem na conversa; documentos com ícone, tamanho e download.
- **Janela nova no computador do usuário**, no mesmo visual: cabeçalho com o técnico, emojis, clipe para anexar, arrastar arquivos, Enter para enviar (Shift+Enter quebra a linha), imagens na conversa e "Salvar" (em Downloads) ou "Abrir". Mensagem nova aparece na frente sem tirar o foco do que o usuário está digitando.
- **Segurança:** no acesso pelo painel o app roda como SYSTEM; a janela de escolher arquivos, a pasta Downloads e o Explorador abrem como o **usuário logado**, nunca com poder de SYSTEM.
- **Chat avulso** (botão de chat no card do dispositivo, fora da sessão) com o mesmo visual, emojis, anexos, "digitando" e leitura. Os anexos passam pelo servidor com um token temporário e ficam visíveis só para a organização do computador. Agentes antigos continuam recebendo o texto.

### Correções
- Arquivos enviados pelo agente sem organização falhavam ao salvar (organização vazia em vez de nula).

## v1.17.1 — 2026-11-27

### Modo de segurança com rede no Wi-Fi
- O Windows só liga a **rede cabeada** no modo de segurança com rede: notebooks no Wi-Fi reiniciavam no modo de segurança, mas sem rede, e o acesso não voltava. Agora, quando o computador está no Wi-Fi (sem cabo ligado), o agente também libera para esse modo o serviço de Wi-Fi (WLAN AutoConfig), as dependências dele, o EapHost (Wi-Fi corporativo com 802.1X) e o driver da placa Wi-Fi daquele computador.
- Essas entradas são retiradas sozinhas quando o computador volta ao Windows normal; as que já existiam não são tocadas.
- A confirmação de "Reiniciar em modo de segurança" avisa quando o computador está no Wi-Fi: algumas placas não funcionam nesse modo mesmo assim, e com cabo é garantido. Se ele não voltar, basta reiniciar: o reinício seguinte já volta ao normal.

## v1.17.0 — 2026-11-27

### Segurança: chave por computador
- Cada agente gera uma **chave secreta própria** e a guarda junto da configuração dele; o servidor guarda só o hash (SHA-256). Depois do primeiro contato, só quem tem a chave conecta com o ID daquele computador: uma máquina infectada que descubra o ID de outra não consegue se passar por ela (receber scripts, sessões e arquivos daquele computador).
- Tentativa com a chave errada é recusada e gera um **alerta** no painel (no máximo um por hora por computador), com o IP de origem.
- Agentes antigos registram a chave sozinhos depois de atualizar. Em **Configuração → Segurança → Exigir chave nos agentes** você passa a recusar agentes sem chave; a tela mostra quantos computadores ainda faltam.
- **Redefinir chave do agente** nos detalhes do computador (administradores), para quando ele for reinstalado, restaurado ou clonado.
- Uma conexão de agente não troca mais de computador no meio, e o "batimento" só vale depois do registro.
- Os instaladores de Linux e macOS passaram a manter a chave ao atualizar (o do Windows já mantinha).

### Controle remoto
- **Tela preta** (Windows): botão na barra. O usuário vê "Manutenção em andamento" em todos os monitores e fica com teclado e mouse bloqueados; o técnico continua vendo e usando a área de trabalho (a cobertura não entra na captura). Desliga sozinha quando a sessão termina.
- **Por grupo de dispositivos**: tela preta (o técnico liga, liga ao conectar ou desativada) e **gravar as sessões**. O servidor confere as duas regras.
- **Anotação ao encerrar**: "Encerrar" pergunta o que foi feito. A anotação fica no histórico de Sessões remotas.
- **GLPI**: com o GLPI configurado (Configuração → GLPI), a anotação pode virar **acompanhamento no chamado nº** ou **chamado novo**, já ligado ao computador quando ele existe no GLPI com o mesmo nome. Se o GLPI recusar (chamado inexistente, token errado), a anotação fica salva e o técnico decide se encerra.
- **Sessões remotas** mostram a anotação, o link do chamado e a **gravação** (assistir ou baixar; só administradores da organização).
- Gravação: os pedaços do vídeo chegam ao servidor em ordem e o último é enviado antes de a aba fechar; o nome do arquivo não aceita mais caracteres de caminho vindos do nome do técnico.

## v1.16.0 — 2026-11-27

### Copiar e colar
- **Corrigido de vez**: no acesso pelo painel o app do usuário roda sem janela principal e a área de transferência dele ficava vazia, então nada era copiado em nenhum sentido. Agora o app usa a área de transferência do Windows direto (texto e arquivos copiados no Explorador), numa thread própria.

### Teclado
- **Menu Atalhos** na barra: Menu Iniciar, Executar (Win+R), Explorador (Win+E), Área de Trabalho (Win+D), Gerenciador de Tarefas, Alt+Tab, Alt+F4, Recorte de tela, Bloquear e Ctrl+Alt+Del. Fora da tela cheia o navegador não recebe esses atalhos (o Windows do técnico pega antes), então o menu manda a sequência certa ao computador remoto.
- **Tecla Windows**: só vai ao computador remoto junto com outra tecla ou sozinha ao soltar. Quando o Windows do técnico captura o atalho (Win+R abre o Executar no computador do técnico), nada é enviado, em vez de abrir o menu Iniciar lá, e aparece a dica de usar o menu Atalhos ou a tela cheia.
- As teclas chegam ao computador remoto sempre na ordem em que foram apertadas.
- Print Screen passou a ser reconhecida.

## v1.15.0 — 2026-11-26

Correções e pedidos do teste da v1.14.0.

### Controle remoto: a causa dos problemas do teste
- **O aceite de 30 s terminava em uns 8 s.** Enquanto o usuário via o pedido de permissão, o serviço que reabre a tela remota quando ela cai achava a sessão parada e reabria o app do usuário, fechando o pedido. Agora ele espera o aceite e não mexe numa sessão com o app conectado.
- **Sessão "sem dados".** Ao ser reaberto, o app criava uma sessão nova no servidor, sem o computador, a organização e as permissões do técnico. Por isso o Painel e o modo de segurança não apareciam, "Reiniciar" dizia "Disponível só no acesso aberto pelo painel", o Ctrl+Alt+Del não funcionava e o histórico de Sessões remotas não mostrava os acessos. O servidor não aceita mais sessão criada pelo app: ela sempre vem do painel, com as regras certas.
- A mensagem "Pedindo permissão ao usuário (aceita sozinho em 30 s)" conta para baixo.

### Sessão encerrada
- Botão **Reconectar** (principal) e **Fechar esta aba**. Reconectar abre uma sessão nova no mesmo computador, com o aceite e o perfil de sempre, e troca a página sozinha.

### Copiar e colar
- **Automático**: o botão "Copiar e colar" saiu da barra. Ctrl+C no seu computador e Ctrl+V na tela remota cola lá o texto ou os **arquivos** copiados (os arquivos vão para a pasta aberta no Explorador ou para a Área de Trabalho). Texto copiado no computador remoto chega na sua área de transferência.
- **Arquivos copiados no computador remoto**: aparece um aviso com os nomes e o botão **Baixar** (o navegador não deixa colocar arquivos no seu Ctrl+V, então eles vão para a pasta Downloads).
- "Digitar texto..." foi para o menu Mais opções. "Copiar e colar automático" liga e desliga tudo isso.

### Arquivos
- **Baixar arquivos do computador** no mesmo padrão do Enviar: começa no disco C:, sem atalhos, com os arquivos, tamanho e data; marque e clique em Baixar. Nada aparece para o usuário antes de começar.
- **Janela de progresso na tela do usuário** ao enviar ou baixar: arquivos, barra de progresso, tempo estimado e **Cancelar**. Se o usuário cancela, os arquivos incompletos são apagados e o técnico é avisado. A barra de envio do técnico também ganhou Cancelar.
- Corrigido: arquivos baixados quebravam as métricas da sessão (faltava um "break" no tratamento das mensagens).

### Dispositivo
- **IP local** nos dados do computador (placas de rede físicas, do inventário), além do IP público.

## v1.14.0 — 2026-11-26

Correções e pedidos do teste da v1.13.0.

### Visualizador
- **Tela de sessão "despadronizada"**: o navegador (ou o proxy, que guarda .js por horas) usava o JavaScript antigo com a página nova, e por isso o nome do computador, o tempo e os botões novos não funcionavam. Agora os scripts do visualizador saem de um endereço que muda a cada versão: não tem como misturar versões.
- **Encerrar fecha a aba.** Quando a sessão termina por outro motivo (recusada, encerrada no computador, sessão parada), aparece um aviso com o motivo e os botões "Ir para o painel" e "Fechar esta aba".
- **Digitar texto**: virou uma janela onde você escreve ou cola o texto, que é digitado tecla por tecla no computador remoto. Serve onde colar não funciona: login do Windows, UAC, chave do BitLocker, programas que bloqueiam Ctrl+V.
- **Reiniciar em modo de segurança** (menu Windows): reinicia em modo de segurança com rede só uma vez e a janela reconecta sozinha. O agente liga no modo de segurança e o reinício seguinte já volta ao Windows normal.

### Arquivos
- **Arrastar para a tela remota salva onde foi solto**: na pasta aberta no Explorador de Arquivos sob o ponto, ou na Área de Trabalho do usuário. Fora de uma pasta, vai para a Área de Trabalho. O técnico recebe o caminho de cada arquivo salvo.
- **Enviar arquivo** abre as pastas do computador remoto (Área de Trabalho, Downloads, Documentos, Área de Trabalho pública e as unidades) para escolher o destino antes de escolher os arquivos.
- Arquivos com o mesmo nome viram "nome (2)" e nada é sobrescrito. A janela em inglês "File transfer complete" na tela do usuário foi removida.

### App do usuário (Windows)
- **Painel do canto**: botão **Ocultar**, que recolhe o painel numa aba na lateral direita (clique nela para mostrar de novo), tempo de conexão numa linha própria e a confirmação de "Encerrar acesso" dentro do próprio painel, sem outra janela.
- **Avisos no visual novo**: mensagens e o pedido de acesso viraram cartões, com botões no padrão do painel. Textos que ainda estavam em inglês foram traduzidos.

### Inventário e diagnóstico
- **Aba Eventos** no dispositivo: eventos do Windows (Sistema, Aplicativo, Segurança e Instalação) ou do journal no Linux, lidos na hora, com filtro por nível, período e texto, mensagem completa ao clicar e exportação em CSV.
- O botão **Ações** do Inventário fica à direita, junto de Exportar, como no Diagnóstico.
- **Diagnóstico**: "Eventos críticos" deixou de contar de novo o desligamento inesperado (Kernel-Power 41), que já tem linha própria. Um ou dois eventos críticos isolados só informam; a partir de 3 vira atenção. A linha mostra a origem dos eventos. Rode o diagnóstico de novo para atualizar o resultado.

## v1.13.0 — 2026-11-26

Fase 2 da modernização do controle remoto, parte 2: o visualizador.

### Barra nova
- Barra fixa no topo, com os botões agrupados (monitores, controle, copiar e colar e arquivos, tela) e o **nome do computador com o tempo de sessão**. Recolhe na seta da direita e lembra a escolha. Em telas menores ficam só os ícones.
- **Monitores na barra**: com 2 a 6 monitores, um botão numerado para cada (o ativo fica destacado). Com um monitor só, o grupo some. Os monitores passam a ser contados a partir de 1.
- **Tela cheia com os atalhos do Windows** (Chrome e Edge): Win, Alt+Tab e Esc vão para o computador remoto. Para sair, segure Esc. O botão acompanha a tela cheia mesmo quando ela é fechada pelo navegador.
- Menus suspensos, avisos e confirmações no mesmo visual do painel.

### Copiar e colar
- **Sincronização automática** do texto copiado entre o seu computador e o remoto, com botão para ligar e desligar em "Mais opções" (guardado no navegador). Não roda em sessões só de visualização nem quando o perfil não permite a área de transferência.
- "Copiar e colar" ganhou **Colar meu texto lá** (coloca o texto na área de transferência do remoto, para usar Ctrl+V) além de **Digitar meu texto** (útil em telas de login).

### Painel lateral
- Botão **Painel** abre, ao lado da tela remota, os dados do computador (uso de CPU, memória e disco, IPs, usuário e a ficha do inventário), o **terminal** e os **scripts rápidos** e o **envio de arquivo** com escolha da pasta, sem sair da sessão. Trocar de aba não perde o terminal nem um envio em andamento. Respeita o acesso ao grupo e o perfil do técnico.

### Reiniciar e voltar
- No menu **Windows**, **Reiniciar e voltar** reinicia o computador sem encerrar a sessão: a página mostra há quanto tempo está esperando e reconecta sozinha quando o computador liga de novo, sem pedir o aceite outra vez. O histórico de sessões continua com um único registro e o aviso de início não é repetido. A espera não conta como sessão parada.

### Correções
- "Reconectando" nunca aparecia no visualizador (nome do evento traduzido por engano).
- A tecla Menu (de contexto) era enviada como Alt.
- "Convidar outras pessoas" não copiava o link quando a sincronização da área de transferência estava desligada ou indisponível.
- Abrir e fechar a barra gerava erro no console e deixava menus abertos.
- O botão de tela cheia ficava marcado depois de sair com Esc.
- A sincronização da área de transferência começava antes da sessão ser aceita.

## v1.12.0 — 2026-11-26

Fase 2 da modernização do controle remoto, parte 1: regras e segurança da sessão.

### Aceite do usuário
- Nova opção **Aceite do usuário** (Configuração → Acesso remoto): **Perguntar e aceitar sozinho** (padrão, em 30 s, ajustável de 5 a 300), **Sempre exigir o aceite** ou **Não perguntar**. A antiga "Pedir consentimento do usuário" vira "Sempre exigir o aceite". Servidores Windows continuam sem pergunta.
- **Regra por grupo** (Organização → Grupos de dispositivos): cada grupo pode seguir o padrão do servidor ou ter a sua (ex.: Servidores sem pergunta, Diretoria exigindo o aceite).
- Na janela do usuário, uma contagem regressiva mostra quando o acesso será permitido. O técnico vê "Pedindo permissão ao usuário (aceita sozinho em 30 s)" e, se for recusado, "O usuário recusou o acesso" ou "O usuário não respondeu".

### Permissões por perfil
- Os perfis de acesso ganharam o que o técnico pode fazer **dentro da sessão**: controlar mouse e teclado (desligado = só ver a tela), enviar e baixar arquivos, usar a área de transferência e Ctrl+Alt+Del / bloquear teclado e mouse / trocar a sessão do Windows. Perfis existentes continuam com acesso completo.
- O visualizador esconde os botões que o perfil não permite, e o **servidor bloqueia** as ações mesmo que alguém altere a página. "Somente visualizar" também passou a ser garantido pelo servidor.

### Sessão parada e avisos
- **Encerrar sessão parada**: sem mouse ou teclado do técnico por 15 minutos (ajustável; 0 desliga), a sessão é encerrada, com aviso 1 minuto antes. Sessões só de visualização não contam. No histórico, aparece como "Encerrada por inatividade".
- **Avisar início de sessão**: em grupos com o sino ligado, cada nova sessão envia e-mail para a lista configurada e/ou um POST em JSON para um webhook (ex.: n8n) com computador, grupo, técnico, login, IP, modo e horário.

## v1.11.0 — 2026-11-26

Primeira fase da modernização do controle remoto (Etapa 2).

### Controle remoto
- **Sessões remotas** (menu novo): histórico de cada sessão com técnico, computador, modo (autônomo ou assistido, só ver), início, duração, IP do técnico e como terminou: encerrada pelo técnico, navegador fechado, conexão perdida, encerrada no computador, recusada pelo usuário ou servidor reiniciado. Cards com total de sessões, tempo, sessões em andamento e técnicos; busca, período (24 h a 1 ano), filtro por técnico e exportação em CSV. Técnicos veem só as próprias sessões. O histórico é guardado por pelo menos 1 ano.

### App do usuário (Windows)
- **Painel novo no canto da tela**: iniciais e nome do técnico, "Controlando este computador" ou "Vendo a tela", há quanto tempo, e o botão **Encerrar acesso**. Pode ser arrastado e fica por cima das outras janelas.
- Corrigida a posição das janelas do app (painel e transferência de arquivos): o cálculo misturava pixels físicos e lógicos, e com escala de 125% ou 150% a janela ficava cortada ou fora do canto.
- **Uma cópia por sessão do Windows**: ao abrir uma nova sessão de controle remoto (ou ao trocar de sessão, bloquear a tela, UAC), as cópias antigas sem técnico conectado fecham na hora, em vez de ficarem abertas por 30 segundos com outra janela no canto.
- Textos em português: pedido de acesso ("O suporte de TI quer acessar este computador", com Permitir/Recusar), janela principal do modo assistido, chat, transferência de arquivos e caixas de mensagem.

### Segurança
- O nome do técnico e da organização entram escapados no comando que abre o app: um nome com aspas não consegue mais acrescentar argumentos (por exemplo, apontar o app para outro servidor). Vale para Windows e Linux.
- No Windows, o ID da sessão e a chave de acesso não vão mais na linha de comando do app (visível para outros programas): seguem por variável de ambiente, que o app apaga ao ler. No Linux, a chave de acesso deixou de aparecer no log do agente.

## v1.10.0 — 2026-11-26

### Inventário
- **Ações em lote**: marque computadores na lista (ou "selecionar todos da lista") e use o menu **Ações** para **atualizar o inventário**, **ligar** (Wake-on-LAN, para os offline), **reiniciar** ou **desligar**. Reiniciar e desligar avisam o usuário e acontecem em 1 minuto; computadores offline ficam de fora.

### Dispositivos
- Menu **Mais** do card ganhou **Reiniciar** e **Desligar** (com aviso ao usuário), ao lado de "Ligar (Wake-on-LAN)".
- **Enviar arquivo** agora abre uma janela para escolher os arquivos (até 20, arrastando ou clicando) e **onde salvar**: Downloads ou Área de Trabalho do usuário logado (inclusive a do OneDrive), Área de Trabalho pública, pasta temporária do agente ou outra pasta digitada (criada se não existir). No fim, o painel mostra **o caminho exato** de cada arquivo, com botão para copiar. Nada é sobrescrito: se o nome já existir, o novo vira "nome (2)".
- Se a janela for fechada antes do fim, um aviso aparece quando o computador terminar de salvar.

### Diagnóstico
- **Um diagnóstico por vez**: enquanto um diagnóstico ou reparo roda, novos testes e reparos ficam bloqueados, com o aviso "Diagnóstico em andamento" e os botões **Reiniciar** (cancela e roda os mesmos testes de novo) e **Cancelar**. Também dá para cancelar em lote pelo menu Executar.
- Cancelar um teste de memória agendado desfaz o agendamento e o reinício no computador.
- Corrigido: diagnósticos antigos presos (ex.: teste de memória de antes de uma atualização) deixavam a lista em "Executando diagnóstico 0/8". Agora só a execução mais recente pode aparecer como em andamento.
- **Saúde dos discos com veredito** (Bom / Atenção / Ruim) por disco, dizendo o motivo:
  - NVMe: log SMART lido direto do SSD (aviso crítico, vida útil, reserva disponível, erros de mídia, temperatura e tempo acima do limite, desligamentos inesperados, TB gravados);
  - SATA: atributos SMART com os limites do fabricante (setores realocados, pendentes e incorrigíveis, erros incorrigíveis, tentativas de girar, comandos expirados, erros de cabo);
  - Linux: o mesmo veredito a partir do smartctl.
  - Erros de cabo (CRC) e desligamentos inesperados são informativos; não condenam o disco.
- **Bateria com veredito**: além do WMI, usa o relatório do Windows (powercfg) para fabricante, química, data de fabricação, **ritmo de desgaste** nos últimos meses e **autonomia estimada** com a carga atual e com a bateria nova.

### Controle remoto
- Fechar a aba ou o navegador sem clicar no X agora encerra a sessão no computador do usuário na hora (o viewer avisa o servidor ao sair). Conexões que somem sem aviso (queda de rede, notebook fechado) caem em até 20 segundos.
- Se a última pessoa sair com o bloqueio ligado, o teclado e o mouse do usuário são liberados automaticamente.
- **Bloquear teclado e mouse** passa a segurar também **touchpad, tela de toque** e teclados/mouses HID de notebooks, que o bloqueio do Windows deixava passar. Só a entrada enviada pelo técnico continua funcionando.

## v1.9.4 — 2026-11-24

### Diagnóstico
- **Teste de memória com resultado automático**: o diagnóstico fica "em andamento" durante o reinício ("Aguardando o reinício e o teste de memória" / "Testando a memória (reinício)") e, quando o computador volta, o agente espera o Windows registrar o resultado e conclui a mesma execução sozinho, com "Sem erros" ou "Encontrou erros". Não precisa mais rodar outro teste.
- Na volta, o agente também **refaz o teste Sistema**, que tinha rodado antes do reinício. Assim "Reinício pendente" e "Último teste de memória" saem atualizados.
- Se o Windows não registrar o resultado em até 45 minutos (teste cancelado com Esc, por exemplo), o teste fica como atenção, com a explicação.
- **Reinício pendente**: arquivos marcados só para apagar no próximo início (sobras de instaladores e agentes, como as do CrowdStrike ou de ferramentas de patch) não geram mais alerta. Continua avisando quando há atualização do Windows, componentes do sistema ou arquivos a substituir.
- Execuções sem nenhuma resposta do agente passam a "Sem resposta" em 5 minutos; com o teste de memória, a espera vai até 14 horas.

## v1.9.3 — 2026-11-24

### Menu Diagnóstico
- **Andamento ao vivo**: enquanto um diagnóstico roda, a coluna Situação mostra uma bolha animada "Executando diagnóstico" com o progresso (ex.: 2/5), e cada teste ainda em execução fica girando na sua coluna; os resultados aparecem um a um, conforme terminam.
- Reparo em andamento aparece como "Reparando: <nome do reparo>" na Situação e "executando agora" em Último reparo.
- O filtro "Executando agora" passa a incluir os reparos em andamento.

## v1.9.2 — 2026-11-24

### Interface
- Fim das caixas de confirmação do navegador ("teste2.cavsul.com.br diz…"): todas as confirmações do painel usam agora uma janela no padrão visual do Remotely, com título, explicação, ícone e botão com o nome da ação. Ações perigosas (excluir, desinstalar agente, testes que reiniciam) ficam em vermelho.
- Vale para: testes rápidos em lote, testes pesados e de memória, desinstalar agente, excluir logs, scripts, agendamentos, convites, grupos, usuários, perfis, chaves de API e restaurar a personalização. Renomear chave de API também usa a janela nova.
- Esc cancela; o foco já fica no botão de confirmar.

## v1.9.1 — 2026-11-24

### Menu Diagnóstico
- O botão de testes em lote virou **Executar**, com menu: **Testes rápidos** (roda direto), **Teste completo** (todos os testes, inclusive o de memória) e **Escolher testes…** (janela com os cards para marcar os testes individuais).
- A janela mostra quantos computadores recebem os testes e quantos ficam de fora por estarem offline, e avisa em destaque quando o teste de memória vai reiniciar as máquinas.
- Novo botão **Reparos** em lote: escolha o reparo, ajuste a unidade ou o horário do reinício e confirme. A janela mostra quais computadores recebem o reparo e quais ficam de fora (offline ou sistema não atendido). Exige a permissão "Executar reparos".

## v1.9.0 — 2026-11-23

### Menu Diagnóstico (novo)
- Novo item **Diagnóstico** no menu lateral, separado do Inventário. A aba Diagnóstico dentro do dispositivo continua igual.
- Cards de saúde no topo (com problema, com atenção, tudo certo, sem diagnóstico), clicáveis para filtrar.
- Filtros logo abaixo dos cards: busca (nome, usuário, grupo, local ou pendência), situação (inclusive "Executando agora"), status online/offline e grupo.
- Lista no modelo do Inventário com **Situação**, o resultado de **cada teste** (discos, bateria, dispositivos, rede, sistema e, opcionalmente, os testes pesados), **Pendências**, **Último diagnóstico** (quando e por quem) e **Último reparo**. Clique em qualquer resultado para abrir o diagnóstico do computador.
- **Execução em lote**: selecione computadores (ou "selecionar todos da lista") e rode os testes rápidos em todos de uma vez. A lista se atualiza sozinha conforme os resultados chegam.
- Colunas configuráveis (mostrar/ocultar e reordenar), salvas por usuário, e exportar/enviar por e-mail a lista filtrada.
- Testes pesados antigos (mais de 30 dias) não contam mais na situação geral do computador.

### Inventário
- Saem a coluna Diagnóstico, os cards de saúde e o filtro de diagnóstico: o Inventário volta a mostrar só hardware, software e patrimônio.

## v1.8.1 — 2026-11-23

### Interface
- **Histórico de scripts** do dispositivo redesenhado, sem o pop-up "Entrada/saída do script": cada execução abre ali mesmo, em estilo terminal (comando, saída e erros), com status de sucesso/erro, shell, usuário e duração.
- Busca no comando e na saída, filtro Todos / Sucesso / Com erro, botões **Copiar comando**, **Copiar saída** e **Executar de novo** (abre o terminal do dispositivo com o comando preenchido) e botão **Terminal** no topo.

- **Colunas da lista do Inventário configuráveis**: botão **Colunas** para mostrar/ocultar e mudar a ordem (arrastando ou pelas setas). "Nome" fica sempre primeiro. A escolha fica salva no seu usuário; "Restaurar padrão" volta ao original. Novas colunas opcionais: IP público, Tags e Última conexão.

### Diagnóstico
- Erros de disco de pen drive, HD externo ou cartão (inclusive unidades já removidas) agora são só **informativos**: não deixam mais o computador com "Atenção" no Inventário, porque não afetam o Windows e não há reparo a fazer no computador.

### Correções
- Acentos trocados na saída do CMD e do Windows PowerShell ("versÆo", "J  existe"): o agente agora lê e escreve na página de código do console do Windows (850 em pt-BR). Vale também para os testes de diagnóstico.
- O CMD não repete mais o cabeçalho "Microsoft Windows [versão...]" e o prompt com o comando na saída.

## v1.8.0 — 2026-11-23

### Reparos remotos (novo)
- Botão **Corrigir** nos itens do diagnóstico com aviso ou problema, e menu **Reparos** na aba Diagnóstico para rodar qualquer reparo à mão.
- Lista fechada de reparos (nada de comando livre), cada um com explicação, duração, confirmação e registro de quem executou:
  - **Reiniciar o computador** com aviso na tela do usuário, em 2 a 60 minutos ou num horário (ex.: 22:00), e **cancelar reinício agendado**;
  - **Verificar o disco** (`chkdsk /scan`, sem reiniciar) e **reparar o disco no próximo reinício**;
  - **Limpeza de disco**: temporários antigos, lixeira, cache do Windows Update e componentes substituídos, mostrando quanto liberou;
  - **Reparar arquivos do Windows** (`DISM /RestoreHealth` + `sfc /scannow`);
  - **Limpar DNS e renovar IP** e **redefinir a rede** (Winsock e TCP/IP);
  - **Destravar o Windows Update** (serviços, cache e nova busca);
  - **Ativar o firewall**, **atualizar o Microsoft Defender** e **sincronizar o relógio**;
  - **Reiniciar o dispositivo com erro** e **procurar alterações de hardware**.
- Depois do reparo, o teste relacionado roda de novo sozinho para mostrar se resolveu. Quando o reparo só vale após reiniciar, aparece o botão para agendar o reinício.
- Nova permissão **Executar reparos** nos perfis de acesso (desligada nos perfis existentes; administradores sempre podem).
- No Linux: reiniciar/cancelar, limpeza (apt/dnf e journal), limpar DNS e sincronizar o relógio.

### Diagnóstico
- **Erros de disco separados por unidade**: pen drive, HD externo ou cartão (inclusive os já removidos) aparecem à parte e não marcam mais "Problema". No disco interno, "Problema" só quando é o disco do sistema e os erros são recentes (últimos 7 dias); o resto vira atenção ou informação.
- **Reinício pendente** mostra quais arquivos estão esperando. Quando são só temporários para apagar, deixa de ser alerta.
- **Diagnóstico agendado** em Configuração do servidor: testes rápidos automáticos a cada N dias em cada computador online, opcionalmente só em horário comercial.

### Inventário
- **Painel de saúde** no topo da lista: quantos computadores estão com problema, com atenção, tudo certo e sem diagnóstico (clique para filtrar).
- Coluna **Diagnóstico** com o resultado mais recente de cada teste e os testes com pendência; filtro por situação e busca `diagnostico:problema`. Também sai na exportação.

### Dispositivos
- Menu **Mais** do card com **Terminal** e **Scripts rápidos** do próprio computador, numa janela: comandos em Windows PowerShell, PowerShell 7, CMD ou Bash, com histórico, e scripts rápidos com um clique.

## v1.7.0 — 2026-11-23

### Exportar e enviar relatórios por e-mail (novo)
- Botões **Exportar** e **Enviar por e-mail** no resultado do diagnóstico, na aba Inventário do dispositivo e na lista do Inventário.
- Formatos: **PDF / Imprimir** (o navegador oferece "Salvar como PDF"), **Excel (CSV)**, **Página HTML** e **JSON**.
- O e-mail leva o relatório formatado no corpo e a planilha CSV em anexo. Até 10 destinatários por envio, separados por `;`. Precisa do SMTP configurado em Configuração do servidor; cada envio fica registrado no log.
- Lista do Inventário: exporta só o que estiver filtrado (busca, status e grupo), com o filtro usado no cabeçalho do relatório.
- CSV com `;` e acentos corretos para abrir direto no Excel. O inventário sai em uma tabela por seção (computador, processadores, memórias, discos, componentes, volumes, rede, antivírus e softwares).
- A chave do produto continua mascarada nos relatórios para quem não é administrador.

### Interface
- Aba **Diagnóstico** redesenhada: testes em cards com ícone, botões "Só os rápidos" e "Limpar", aviso quando o dispositivo está offline, histórico ao lado do resultado, resumo com atalhos para cada teste e itens em lista legível.

### Correções
- Telas sem estilo depois de atualizar o servidor: o navegador guardava o CSS antigo. Agora os arquivos de estilo e scripts têm uma versão no endereço, e cada atualização carrega os novos automaticamente, sem precisar de Ctrl+F5.

### Segurança
- Planilhas exportadas protegidas contra injeção de fórmulas (células que começam com `=`, `+`, `-` ou `@`).
- Relatórios HTML com todo o conteúdo vindo do agente escapado; a impressão roda num iframe isolado, sem scripts.

## v1.6.1 — 2026-11-23

### Correções
- Sem o aviso `Failed to determine the https port for redirect` no log do Docker. O redirecionamento para HTTPS só fica ativo quando o próprio servidor tem uma porta HTTPS; atrás de proxy (aaPanel, Nginx), quem faz o HTTPS e o redirecionamento é o proxy.

## v1.6.0 — 2026-11-23

### Diagnóstico remoto (novo)
- Nova aba **Diagnóstico** nos detalhes do dispositivo, ao lado de Inventário. Escolha os testes, clique em **Executar** e acompanhe o resultado teste a teste, com ✅/⚠️/❌, explicação e recomendação em cada item.
- **Testes rápidos** (segundos, sem atrapalhar o usuário):
  - **Saúde dos discos**: saúde informada pelo Windows, temperatura, desgaste do SSD, erros corrigidos e não corrigidos, horas ligado, previsão de falha SMART e espaço livre dos volumes.
  - **Bateria**: saúde (capacidade real × de fábrica), ciclos e carga atual.
  - **Dispositivos com erro**: drivers com problema (o ponto amarelo do Gerenciador de Dispositivos), telas azuis, desligamentos inesperados, erros de hardware (WHEA), erros de disco e eventos críticos.
  - **Rede**: velocidade do link, sinal do Wi-Fi, ping do gateway e da internet com perda de pacotes, tempo do DNS e conexão com o servidor do Remotely.
  - **Sistema**: tempo ligado, reinício pendente, última atualização do Windows, antivírus, firewall, BitLocker, ativação e resultado do último teste de memória.
- **Testes pesados** (com confirmação):
  - **Velocidade do disco**: grava e lê até 1 GB sem cache e mede MB/s.
  - **Estresse de CPU**: 60 s a 100%, medindo frequência (detecta throttling) e temperatura.
  - **Teste de memória**: agenda o Diagnóstico de Memória do Windows e reinicia em 2 minutos, com aviso ao usuário. O resultado aparece no teste Sistema depois do reinício.
- Histórico das últimas 20 execuções por dispositivo. Executar exige a permissão **Gerenciar dispositivos**.
- Linux: discos pelo smartctl, bateria, erros do kernel, rede, reinício pendente, velocidade do disco e estresse de CPU.
- Migração de banco `Add_DeviceDiagnostics`.

### Interface
- Menu lateral na ordem Dispositivos, Inventário, Controle remoto e Scripts.

## v1.5.1 — 2026-11-23

### Segurança
- **`X-Forwarded-Host` deixou de ser aceito.** Um cliente podia enviar esse cabeçalho através do proxy (o aaPanel repassa cabeçalhos desconhecidos) e trocar o endereço usado nos links de e-mail, por exemplo o de redefinição de senha, apontando para outro site. Agora só `X-Forwarded-For` e `X-Forwarded-Proto` são lidos; o endereço vem do `Host` original.
- **Confiança em proxies mais restrita no Docker.** Por padrão, o servidor aceita `X-Forwarded-*` só da rede interna do próprio contêiner (por onde chega o proxy da mesma máquina). Antes aceitava de qualquer rede privada, e um computador da rede local que acessasse a porta 5000 diretamente podia forjar o próprio IP (escapando do limite de tentativas de login por IP). Para proxy em outra máquina, use `TrustPrivateNetworkProxies=true` ou cadastre o IP em **Proxies conhecidos**.
- **Chave do produto do Windows** (número de série do SO) aparece inteira só para administradores; os demais usuários veem só o último bloco. Vale para o card, os detalhes, o inventário e a API.
- O agente ignora pedidos repetidos de inventário feitos em menos de 1 minuto, para o painel não deixar a máquina coletando sem parar.

## v1.5.0 — 2026-11-23

### Inventário mais completo (como o GLPI Inventory)
- **Controladoras**: todos os dispositivos PCI do computador, com o nome da base **pci.ids** (a mesma do GLPI), por exemplo "Alder Lake PCH USB 3.2 xHCI Host Controller", e o nome do Windows na coluna Interface. A base vai embutida no servidor.
- **Placas de rede** físicas com fabricante, nome pela pci.ids e endereço MAC.
- **Processador** lido da tabela SMBIOS (a fonte do dmidecode): frequência máxima e base, núcleos, threads, soquete e fabricante.
- **Memória** com a frequência nominal do módulo (a que o GLPI mostra), a frequência em uso e a posição no barramento.
- **Bateria** com química, voltagem, capacidade de projeto, capacidade real com percentual e data de fabricação. Os dados do SMBIOS e do driver de bateria são juntados numa linha por bateria física.
- **Placa de vídeo** com chipset e memória em MB.
- Cada tipo de componente mostra as próprias colunas e a quantidade, na ordem do GLPI.
- Linux: dispositivos PCI pelo `/sys/bus/pci`, SMBIOS por `/sys/firmware/dmi/tables/DMI` e baterias com voltagem e capacidade em mWh.

## v1.4.0 — 2026-11-23

### Inventário
- Nova página **Inventário** (menu lateral, no lugar de "Detalhes do dispositivo"): lista todos os computadores que o usuário pode acessar, no estilo do GLPI, com nome, usuário, localização, status, número de série, tipo, fabricante, modelo, sistema, processador, memória, disco, número de inventário, grupo, versão do agente e data do último inventário. Clique no cabeçalho para ordenar.
- **Busca inteligente**: o texto livre procura em todos os campos e também no inventário (softwares instalados, IPs, MACs, componentes, antivírus). Aceita `campo:valor` (`tipo:notebook`, `software:chrome`, `local:matriz`, `status:offline`...), frases entre aspas e `-` para excluir. Filtros rápidos de status e grupo.
- **Número de série do SO** e **ID do produto** separados, como no GLPI: o número de série é a chave do produto (decodificada do registro ou a chave OEM do firmware) e o ID do produto é o `00329-...`. Inventários antigos são ajustados automaticamente.
- Coluna de processador no resumo do dispositivo (migração `Add_DeviceProcessorName`).

### Dispositivos
- O card aberto mostra **exatamente os mesmos dados** da página de detalhes (bloco "Computador").
- Memória e armazenamento mostram só o total (ex.: `15.7 GB`, `237.0 GB`).
- Removidos os botões **Ver discos** (o inventário mostra discos e volumes).

### Correções
- Abrir um dispositivo a partir da página de detalhes (ou trocar de um dispositivo para outro) mostrava "Dispositivo não encontrado": a página não recarregava quando só o ID mudava.

## v1.3.2 — 2026-11-23

### Downloads
- O cliente de suporte agora baixa com nome simples: **`Remotely_Desktop_x64.exe`**, **`Remotely_Desktop_x86.exe`** e **`Remotely_Desktop`** (Linux), sem o endereço do servidor no nome.
- O endereço do servidor e a organização passam a ir gravados no final do próprio executável, e o cliente lê de lá ao abrir. Renomear o arquivo não quebra mais a conexão. Clientes baixados antes continuam funcionando (o formato antigo no nome ainda é aceito).
- Vale também para os binários personalizados (`/api/custom-binaries`).

## v1.3.1 — 2026-11-23

### Correções
- Downloads do cliente de suporte e dos instaladores com `Cache-Control: no-store`. Antes o navegador podia reaproveitar um download anterior e manter o nome antigo do arquivo (por exemplo, com `http~`), mesmo depois de o proxy ou o servidor já estarem corretos.

## v1.3.0 — 2026-11-23

### Inventário dos dispositivos
- Nova aba **Inventário** nos detalhes do dispositivo, no estilo do GLPI Inventory, com seções:
  - **Sistema operacional**: nome, edição, versão (25H2), build, arquitetura, **número de série do SO** (ID do produto), status da licença, idioma, fuso, instalação e última inicialização.
  - **Componentes**: BIOS/firmware (versão, data, UEFI, Secure Boot), placa-mãe, processadores, memórias (slot, tipo, frequência, fabricante, part number, série), discos (SSD/HD, NVMe/SATA, firmware, série, saúde), placas de vídeo, monitores, placas de som, controladoras, bateria (saúde) e TPM.
  - **Volumes**: uso, sistema de arquivos e BitLocker.
  - **Softwares**: lista com busca por nome, versão ou editor.
  - **Portas de rede**: MAC, IPv4/IPv6, máscara, gateway, DNS, DHCP, velocidade e status (adaptadores virtuais ficam ocultos por padrão).
  - **Antivírus**: produto, versão, se está ativo e atualizado (Central de Segurança e Microsoft Defender).
- Resumo no topo dos detalhes e no card: **tipo** (Desktop, Notebook, Servidor, Máquina virtual...), **fabricante**, **modelo**, **número de série**, **UUID**.
- Campos manuais **Número de inventário** (placa de patrimônio) e **Localização**, editáveis no card e nos detalhes.
- A busca de dispositivos encontra por número de série, patrimônio, modelo, fabricante, localização e tipo.
- O agente coleta ao conectar e a cada 12 horas; o botão **Atualizar inventário** pede uma coleta na hora. Windows via WMI e registro; Linux via DMI, `/proc`, `lsblk`, `lspci`, `dmidecode` e `dpkg`/`rpm`; macOS com dados básicos.
- API: `GET /api/Devices/{id}/inventory`.
- Migração de banco `Add_DeviceInventory` (SQLite, SQL Server e PostgreSQL), aplicada automaticamente ao iniciar.

### Nome do usuário
- O agente do Windows envia **nome e sobrenome em campos separados** (vindos do Active Directory). Para agentes antigos ou contas fora do domínio, o servidor separa o nome de exibição ("Silva, Michael" → nome Michael, sobrenome Silva).
- Nova opção em **Configuração → Geral → Exibição do nome do usuário**: "Nome Sobrenome" (padrão no Brasil), "Sobrenome, Nome" (EUA) ou como o sistema informa.

### Login e downloads
- Removido o link **"Entrar em uma sessão"** da tela de login.
- **Download do cliente sem `http~` atrás de proxy HTTPS:** o servidor agora identifica o HTTPS também pelo endereço da página que fez o download (e por `X-Forwarded-Ssl`, `X-Forwarded-Scheme` e `Front-End-Https`). O arquivo sai como `Remotely_Desktop_x86 (suporte.empresa.com.br).exe` mesmo quando o aaPanel não envia `X-Forwarded-Proto`. Vale também para os instaladores dos agentes.

### Correções
- O agente chamava `CheckForPendingSriptRuns` (com erro de digitação) ao conectar, e os scripts pendentes não eram executados até o próximo heartbeat.
- Execução de processos externos podia travar quando a saída era grande (a saída era lida só depois de o processo terminar).
- Os detalhes do dispositivo salvavam sem esperar o banco e sem conferir de novo o acesso ao dispositivo.

## v1.2.1 — 2026-11-23

### Login e downloads
- No login, o título, o texto e a área **"Precisa de suporte agora?"** ficam centralizados no painel esquerdo, também em telas grandes.
- **"Reenviar confirmação de e-mail"** só aparece quando o servidor exige confirmar o e-mail antes do primeiro acesso.
- Página pública de **Downloads** centralizada, com os cards ocupando a largura.
- **Nome curto no download do cliente de suporte:** `Remotely_Desktop_x64 (suporte.empresa.com.br).exe`, `Remotely_Desktop_x86 (...)` e `Remotely_Desktop (...)` no Linux, no lugar de `Remotely_Desktop[gq5Pcm...]`. O endereço entre parênteses é o que o cliente usa para achar o servidor; o formato antigo continua aceito.

### Dispositivos
- O card e os detalhes mostram o **nome e sobrenome** do usuário conectado, além do usuário (ex.: "Michael Rodrigues · ums112").
- **Sistema operacional com nome comercial e versão separados**: "Microsoft Windows 11 Enterprise" e, abaixo, "10.0.26300 · 25H2". No Linux, o nome da distribuição e a versão do kernel. Agentes antigos já aparecem como "Microsoft Windows 11" + versão.

### Proxy reverso
- Em Docker, o servidor passa a aceitar os cabeçalhos `X-Forwarded-*` de proxies em redes privadas (opção `TrustPrivateNetworkProxies`). Antes, atrás do aaPanel/Nginx o acesso era visto como `http` e o IP público dos dispositivos aparecia como o IP interno do Docker (ex.: `172.19.0.1`).

## v1.2.0 — 2026-11-23

### Perfis de acesso
- Nova seção **Perfis de acesso** na página Organização: crie perfis como "Técnico N1" ou "Somente consulta" e escolha o perfil de cada usuário direto na tabela de usuários.
- Cada perfil define:
  - **Acesso remoto** (controle remoto, somente visualizar e chat);
  - **Scripts e terminal** (terminal, executar, criar e agendar scripts);
  - **Gerenciar dispositivos** (editar apelido/grupo/observações, enviar arquivos, ligar via WoL, desinstalar o agente);
  - **Grupos visíveis**: com "Só os grupos escolhidos", os usuários do perfil passam a ver só os dispositivos desses grupos.
- As permissões valem no servidor (não só escondem botões): ações bloqueadas mostram um aviso e ficam registradas no log.
- Administradores sempre têm acesso total; usuários sem perfil continuam como antes.
- Os perfis ficam na tabela de configurações do banco, sem migração.


### Interface
- **Uma tela só para quem não está logado:** a página inicial pública foi removida e o endereço raiz abre direto o login.
- O login ganhou a área **"Precisa de suporte agora?"** com os clientes de suporte instantâneo (Windows 64/32 bits e Linux), além de links para entrar em uma sessão, todos os downloads e **Sobre**.
- Páginas públicas (Downloads, Sobre, Solicitar suporte) usam uma barra superior simples, sem o menu lateral.
- **"Criar uma conta"** só aparece enquanto o cadastro estiver liberado (pelo padrão, antes da primeira conta). Num servidor novo, o login mostra o aviso de primeiro acesso.
- **Avisos visíveis:** as mensagens de "salvo", "criado" e de erro agora aparecem como cartão no canto superior direito, com ícone e cor, por mais tempo. Antes ficavam escondidas atrás da barra de salvar e pareciam não acontecer.

### Scripts
- Aba **Biblioteca** com lista por pasta, busca, filtro "Todos/Meus", editor com contagem de linhas, chaves para "Público" e "Script rápido" e alertas de erro recolhíveis.
- Aba **Executar** em dois passos (script e onde executar), com seleção de grupos e dispositivos lado a lado, filtro de online, resumo e opção de executar nos offline quando conectarem.
- Aba **Agendamentos** com lista mostrando a próxima execução, formulário único (nome, script, primeira execução, repetição, recuperar atrasados) e o mesmo seletor de grupos e dispositivos.

### Conexão em tempo real
- **Correção: botões sem resposta na imagem Docker.** A imagem da v1.1.0 não trazia o script do Blazor (`_framework/blazor.web.js`, resposta 404), então as páginas abriam mas nada era interativo (salvar, criar grupo etc.). A imagem agora é publicada para `linux-x64`, como o pacote do release, o build confere se o script está presente e o servidor usa `MapStaticAssets()`.
- Quando a conexão em tempo real (`/_blazor`) não sobe, aparece um aviso explicando que os botões não vão responder e o que conferir no proxy. Antes a tela parecia normal, mas nada funcionava.
- Tela de reconexão em português.
- README com configuração de Nginx/aaPanel para WebSocket e um roteiro de diagnóstico.
- Teste de fumaça verifica `/_blazor/negotiate` e o `blazor.web.js`.

## v1.1.0 — 2026-11-19

### Interface
- **Visual novo** em todo o painel, com design system próprio (temas escuro e claro), ícones Font Awesome e cabeçalho padrão nas páginas.
- **Dispositivos:** indicadores (total, online, offline, selecionados), busca e filtros numa barra só, paginação no rodapé e estado vazio com atalho para implantar.
- **Cards de dispositivo** com ícone do sistema, status, barras de CPU/memória/disco e ações rápidas (conectar, chat, somente visualizar). Aberto, o card mostra inventário, ações e edição de apelido, grupo, tags e observações lado a lado.
- **Login e cadastro** em tela própria, com a marca da organização; **Minha conta** dentro do painel com menu lateral.
- **Configuração do servidor** organizada por seções (Geral, Segurança, Acesso remoto, E-mail, Rede e registros, Dispositivos banidos, Administradores), com chaves liga/desliga, descrição de cada opção, listas editáveis e barra de salvar fixa.
- Páginas de organização, chaves de API, downloads, implantar, scripts, logs, preferências, personalização, detalhes do dispositivo, alertas, terminal, chat e viewer redesenhadas.
- **Sobre e créditos** atualizados para o fork mantido por Michael Rodrigues, com crédito ao projeto original.

### API
- **Swagger** habilitado por padrão em `/swagger`, só para usuários logados, com esquema de autenticação `X-Api-Key` e apenas os endpoints `/api`.
- Controllers registrados com `AddControllers()`, o que faltava para a documentação listar a API.

### Plataforma
- **Agents e clientes de desktop migrados para .NET 10** (PowerShell SDK 7.6, Avalonia 11.3) e compilados no CI deste repositório, em vez de virem do último release oficial (2024).
- Vulnerabilidade do `Tmds.DBus.Protocol` (dependência do Avalonia no Linux) corrigida.
- Pacotes publicam só os recursos em inglês e português.
- O indicador de agente desatualizado compara com a versão dos agents distribuídos pelo servidor.

### Release
- **Pacote do servidor muito menor**: só Linux x64, sem os agents e sem os runtimes de outras plataformas.
- Agents num pacote separado (`Remotely_Agents.zip`). O `remotely_upgrade.sh` só baixa esse pacote quando ele muda; o `remotely_install.sh` baixa os dois.
- Imagem Docker montada com os agents compilados no mesmo build.
- Teste de fumaça cobre Swagger e os arquivos dos agents.

## v1.0.0 — 2026-11-19

Primeira versão do fork, baseada no último código do [immense/Remotely](https://github.com/immense/Remotely) (dez/2024).

### Plataforma
- Servidor migrado para **.NET 10**, com ASP.NET Core, EF Core e Npgsql 10. Agents e desktop continuam em .NET 8.
- **Imagem Docker própria** (`michechel10/remotely`, também no GHCR):
  - build multi-stage;
  - executa sem root;
  - healthcheck;
  - instaladores dos agents incluídos.
- `docker-compose.yml` com volume nomeado e `.env.example`.
- **Releases com pacote pronto** (`Remotely_Server_Linux-x64.zip` + SHA-256), usados pelos scripts de instalação e atualização.

### Interface
- Interface traduzida para **português (pt-BR)**: páginas, telas de conta, mensagens, ajuda e viewer de controle remoto.
- Novo visual (temas escuro e claro):
  - barra lateral por seções;
  - cartões de dispositivos modernos;
  - layout responsivo;
  - viewport corrigido para celular.

### Segurança
- Filtros de API (`ApiAuthorizationFilter`/`ExpiringTokenFilter`) liberavam a requisição em caso de exceção. Agora negam o acesso.
- Páginas com `[Authorize]` agora são protegidas também na navegação interativa (`AuthorizeRouteView`).
- Bloqueio de conta após 5 tentativas, senha mínima de 8 caracteres e rate limit por IP nos endpoints de autenticação.
- Validação do ID da organização antes de gravá-lo nos instaladores `.ps1`/`.sh` (injeção de comandos via link).
- Correção de XSS armazenado:
  - saída de scripts e discos do dispositivo codificados em HTML;
  - viewer usa `textContent`.
- IDs de sessão assistida com RNG criptográfico e limite de tentativas inválidas por IP.
- A opção "Exigir login na página de controle remoto" também vale no hub do viewer.
- `AgentHub` só repassa mensagens de dispositivos registrados.
- Logs do servidor restritos a administradores do servidor.
- Verificação de organização em arquivos compartilhados e scripts salvos.
- Cabeçalhos de segurança (`nosniff`, `frame-ancestors`, `Referrer-Policy`).
- Swagger desativado em produção.
- Chaves de Data Protection persistidas em `AppData`.
- Dependências atualizadas: MailKit, MimeKit, MessagePack e System.Security.Cryptography.Pkcs. Removido o pacote de scaffolding que trazia Microsoft.Build vulnerável.
- Novas opções: `EnableSwagger`, `AllowedFrameAncestors`, `AuthRateLimitPerMinute`.

### Correções de bugs
- Upload via `/api/FileSharing` nunca salvava arquivos.
- `/api/ScriptResults/{id}` serializava a `Task` em vez do resultado.
- `GenerateResetUrl` retornava `null`.
- Usuários convidados não eram encontrados no login.
- Sessões autônomas não reconectavam após queda do screen caster.
- Download do desktop para macOS ignorava a organização.
- Handler `async void` do terminal podia derrubar o processo.
- CI usava .NET 7 com projetos .NET 8.
- Variável `DockerGatewayIp` com nome errado no compose.

### Scripts
- `remotely_install.sh`:
  - baixa o release do fork em vez de compilar no servidor;
  - instala só o ASP.NET Core Runtime 10;
  - renova o Let's Encrypt automaticamente;
  - Kestrel só em `127.0.0.1`;
  - permissões restritas em `AppData`;
  - pergunta se mantém os dados ao reinstalar.
- `remotely_upgrade.sh`:
  - atualiza pelo release (`--version`);
  - para o serviço antes do backup;
  - preserva `appsettings.json` e instaladores;
  - move o banco SQLite antigo da raiz para `AppData` (antes ele era apagado na atualização);
  - religa a versão anterior se a atualização falhar.
- `remotely_remove.sh`: não apaga nada se o backup final falhar.
