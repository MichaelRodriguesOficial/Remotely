## Instalação

**Docker**
```bash
docker pull michechel10/monitaris:{{VERSION}}
# ou: ghcr.io/michaelrodriguesoficial/monitaris:{{VERSION}}
```
Veja `docker-compose/docker-compose.yml` e `docker-compose/.env.example`.

**Ubuntu (sem Docker)**
```bash
curl -fsSLO https://raw.githubusercontent.com/MichaelRodriguesOficial/Monitaris/master/monitaris_install.sh
sudo bash monitaris_install.sh
```

**Vindo do Remotely (até a v1.73.1):** troque só a imagem no seu `docker-compose`, de `michechel10/remotely` para `michechel10/monitaris`. Os dados continuam.

**Atualizar uma instalação sem Docker:** `sudo ./monitaris_upgrade.sh`. O banco é preservado e movido para `AppData`, se preciso.

Pacotes anexados pelo workflow **Release** (com SHA-256):
- `Monitaris_Server_Linux-x64.zip`: servidor;
- `Monitaris_Agents.zip`: agents e clientes de suporte (extraídos em `wwwroot/Content`).

---

