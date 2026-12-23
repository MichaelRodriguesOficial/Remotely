#!/bin/bash
# Agente Windows v1.73.1 instalado -> o servidor novo manda atualizar -> confere a migração, a desinstalação e a
# volta para o agente antigo quando o novo não sobe. Roda no Git Bash do runner (administrador).
set -u
WS=$(cygpath -u "$GITHUB_WORKSPACE"); SRV=$WS/srv; . "$WS/.github/scripts/comum.sh"
mkdir -p "$WS/mig"; cd "$WS/mig"
BASE=http://localhost:5050
ps() { powershell.exe -NoProfile -ExecutionPolicy Bypass "$@"; }
svc() { ps -Command "(Get-Service -Name $1 -ErrorAction SilentlyContinue).Status" | tr -d '\r'; }
PF="/c/Program Files"; LOG="$TEMP/Monitaris_Install.txt"
dump() {
  echo "Remotely_Service=$(svc Remotely_Service) Monitaris_Service=$(svc Monitaris_Service)"
  ls "$PF/Monitaris" 2>&1 | wc -l; echo "Pasta antiga:"; ls -laR "$PF/Remotely" /c/ProgramData/Remotely 2>&1 | head -30
  for l in "$LOG" /c/Windows/Temp/Monitaris_Install.txt /c/Windows/SystemTemp/Monitaris_Install.txt; do [ -f "$l" ] && { echo "== $l"; iconv -f UTF-16LE -t UTF-8 "$l" 2>/dev/null || cat "$l"; }; done
  tail -n 40 /c/ProgramData/*/Logs/*Agent*/*.log 2>/dev/null; tail -n 60 "$SRV/server.log"
}
[ -f old.zip ] || curl -fsSL "https://github.com/$GITHUB_REPOSITORY/releases/download/v1.73.1/Remotely_Agents.zip" -o old.zip
"$PY" -c "import zipfile;z=zipfile.ZipFile('old.zip');[z.extract(n) for n in ('Remotely-Win-x64.zip','Install-Remotely.ps1')]"

(cd "$SRV" && ASPNETCORE_URLS=$BASE ASPNETCORE_ENVIRONMENT=Production ./Monitaris_Server.exe > server.log 2>&1 &)
wait_server || { cat "$SRV/server.log"; fail "Servidor não respondeu no Windows"; }
[ "$(register_admin)" = "302" ] || fail "Cadastro falhou"
DB=$(cygpath -w "$SRV/Monitaris.db"); ORG=$(query "$DB" 'select ID from Organizations')

mkdir -p /c/ProgramData/Remotely; echo '{"Caption":"teste","Text":null}' > /c/ProgramData/Remotely/lostmode-teste.json
ps -File Install-Remotely.ps1 -OrganizationId "$ORG" -ServerUrl "$BASE" -Path "$(cygpath -w "$PWD/Remotely-Win-x64.zip")" > /dev/null
ID=$("$PY" -c "import json;print(json.load(open(r'C:\Program Files\Remotely\ConnectionInfo.json',encoding='utf-8-sig'))['DeviceID'])")
echo "Agente antigo instalado: $ID ($(svc Remotely_Service))"; [ -n "$ID" ] || fail "O agente antigo não instalou"

# A partir daqui ninguém mexe: o servidor vê o agente desatualizado e manda ele se reinstalar.
for _ in $(seq 1 100); do
  [ "$(svc Monitaris_Service)" = "Running" ] && [ -z "$(svc Remotely_Service)" ] && [ ! -e "$PF/Remotely" ] && OK=1 && break
  sleep 4
done
[ "${OK:-0}" = 1 ] || { dump; fail "O agente Windows não migrou"; }
NEWV=$(tr -d '\r\n' < "$SRV/wwwroot/Content/AgentVersion.txt")
for _ in $(seq 1 20); do [ "$(query "$DB" 'select AgentVersion from Devices')" = "$NEWV" ] && UP=1 && break; sleep 3; done
[ "${UP:-0}" = 1 ] || { dump; fail "O agente novo não conectou: $(query "$DB" 'select ID,AgentVersion from Devices') (esperado $NEWV)"; }
[ "$(query "$DB" 'select ID from Devices')" = "$ID" ] || fail "O computador mudou de ID ou duplicou"
[ -f /c/ProgramData/Monitaris/lostmode-teste.json ] || fail "Os dados de ProgramData não foram copiados"
[ ! -e /c/ProgramData/Remotely ] || fail "Sobrou C:\\ProgramData\\Remotely"
[ ! -e "$PF/Monitaris/Remotely_Agent.exe" ] || fail "Sobrou o executável com o nome antigo"
ps -Command "if (Test-Path HKLM:\SOFTWARE\Remotely) { exit 1 }; if (-not (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Monitaris')) { exit 2 }" || fail "Registro do Windows incorreto ($?)"
echo "Migração automática OK: mesmo ID $ID, versão $NEWV"

curl -fsS "$BASE/Content/Install-Remotely.ps1" -o Install-Monitaris.ps1   # pelo endereço antigo, de propósito
ps -File Install-Monitaris.ps1 -OrganizationId "$ORG" -ServerUrl "$BASE" -Uninstall > /dev/null
[ -z "$(svc Monitaris_Service)" ] && [ ! -e "$PF/Monitaris/Monitaris_Agent.exe" ] || { dump; fail "A desinstalação não tirou tudo"; }

# Volta: o pacote novo tem um executável que não abre.
ps -File Install-Remotely.ps1 -OrganizationId "$ORG" -ServerUrl "http://localhost:5999" -Path "$(cygpath -w "$PWD/Remotely-Win-x64.zip")" > /dev/null
ID2=$("$PY" -c "import json;print(json.load(open(r'C:\Program Files\Remotely\ConnectionInfo.json',encoding='utf-8-sig'))['DeviceID'])")
"$PY" -c "import zipfile;z=zipfile.ZipFile('ruim.zip','w');z.writestr('Monitaris_Agent.exe','nao abre')"
ps -File Install-Monitaris.ps1 -OrganizationId "$ORG" -ServerUrl "http://localhost:5999" -Path "$(cygpath -w "$PWD/ruim.zip")" && RC=0 || RC=$?
sleep 5
ID3=$("$PY" -c "import json;print(json.load(open(r'C:\Program Files\Remotely\ConnectionInfo.json',encoding='utf-8-sig'))['DeviceID'])")
[ "$(svc Remotely_Service)" = "Running" ] && [ -z "$(svc Monitaris_Service)" ] && [ "$ID2" = "$ID3" ] || { dump; fail "Com o agente novo quebrado, o antigo não voltou"; }
echo "::notice title=Migração Windows::v1.73.1 migrou sozinho com o mesmo ID; desinstalação limpa; com pacote quebrado o agente antigo voltou"
