#!/bin/bash
# Servidor v1.73.1 com um usuário e um agente Linux de verdade -> troca só a imagem -> confere que o login, o
# computador (mesmo ID) e o agente continuam, já com o nome novo. Usa a imagem monitaris:test já compilada.
set -u
cd "$(mktemp -d)"
. "$GITHUB_WORKSPACE/.github/scripts/comum.sh"
BASE=http://localhost:5050
DATA=$PWD/dados; mkdir "$DATA"; sudo chown -R 1654:1654 "$DATA"
run_server() { # imagem; variáveis com o prefixo antigo, como no docker-compose de quem já usa
  docker run -d --name srv -p 5050:5000 -v "$DATA:/app/AppData" \
    -e Remotely_ApplicationOptions__DbProvider=SQLite -e "Remotely_ConnectionStrings__SQLite=Data Source=/app/AppData/Remotely.db" "$1" > /dev/null
  wait_server || { docker logs srv | tail -40; fail "Servidor $1 não respondeu"; }
}
db() { sudo cp "$DATA"/Remotely.db* . 2>/dev/null; sudo chown "$USER" Remotely.db*; query Remotely.db "$1"; }

run_server michechel10/remotely:1.73.1
[ "$(register_admin)" = "302" ] || fail "Cadastro no servidor antigo falhou"
ORG=$(db 'select ID from Organizations')
curl -fsS "$BASE/api/ClientDownloads/UbuntuInstaller-x64/$ORG" -o install-old.sh
sudo bash install-old.sh > install-old.log 2>&1
for _ in $(seq 1 40); do ID=$(db 'select ID from Devices'); [ -n "$ID" ] && break; sleep 3; done
[ -n "$ID" ] || { sudo journalctl -u remotely-agent | tail -40; fail "Agente antigo não apareceu no servidor antigo"; }
OLDV=$(db 'select AgentVersion from Devices'); echo "Agente antigo: $ID versão $OLDV"

docker rm -f srv > /dev/null
run_server monitaris:test
[ "$(login_admin)" = "200" ] || { docker logs srv | tail -60; fail "Login do usuário antigo não funcionou no servidor novo"; }
[ ! -e "$DATA/Monitaris.db" ] || fail "O servidor novo criou outro banco"
echo "Servidor: login e permissões do usuário antigo OK"

for _ in $(seq 1 100); do
  systemctl is-active --quiet monitaris-agent && [ ! -e /usr/local/bin/Remotely ] && [ "$(db 'select AgentVersion from Devices')" != "$OLDV" ] && OK=1 && break
  sleep 4
done
if [ "${OK:-0}" != 1 ]; then
  systemctl status monitaris-agent remotely-agent monitaris-switch --no-pager; sudo ls -la /usr/local/bin/Monitaris /usr/local/bin/Remotely | head -40
  sudo journalctl -u remotely-agent -u monitaris-agent -u monitaris-switch --no-pager | tail -120; sudo cat /var/log/monitaris/*.log; docker logs srv | tail -40
  fail "O agente Linux não migrou"
fi
[ "$(db 'select ID from Devices')" = "$ID" ] || fail "O computador mudou de ID ou duplicou: $(db 'select ID from Devices')"
systemctl cat remotely-agent > /dev/null 2>&1 && fail "O serviço antigo continua instalado"
sudo test ! -e /usr/local/bin/Monitaris/Remotely_Agent || fail "Sobrou o executável com o nome antigo"
docker rm -f srv > /dev/null

# Sem nenhuma variável: só a imagem e a pasta de dados. Também tem que achar o Remotely.db.
docker run -d --name srv -p 5050:5000 -v "$DATA:/app/AppData" monitaris:test > /dev/null
wait_server; [ "$(login_admin)" = "200" ] || fail "Sem variáveis, o servidor não usou o Remotely.db"
[ ! -e "$DATA/Monitaris.db" ] || fail "Sem variáveis, o servidor criou outro banco"

# Desinstalar tira tudo.
curl -fsS "$BASE/api/ClientDownloads/UbuntuInstaller-x64/$ORG" -o install-new.sh && sudo bash install-new.sh --uninstall
[ ! -e /usr/local/bin/Monitaris ] || fail "A desinstalação deixou a pasta"
docker rm -f srv > /dev/null
echo "::notice title=Migração Linux::Servidor e agente v1.73.1 migrados: mesmo login, mesmo ID, serviço monitaris-agent"
