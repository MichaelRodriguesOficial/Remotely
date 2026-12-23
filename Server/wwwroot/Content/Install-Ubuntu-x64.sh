#!/bin/bash
HostName=
Organization=
# Grupo e tags escolhidos em "Instalar agente" (o servidor preenche; o agente manda na primeira conexão).
EnrollGroupId=
EnrollTags=
GUID=$(cat /proc/sys/kernel/random/uuid)
UpdatePackagePath=""
InstallDir="/usr/local/bin/Monitaris"
# Ate a v1.73.1 o programa se chamava Remotely: o agente antigo e migrado com o mesmo ID e a mesma chave.
OldInstallDir="/usr/local/bin/Remotely"
OldService="remotely-agent"
# Pasta temporaria nova e so do root: em /tmp com nome fixo, outro usuario poderia trocar o pacote
# (ou criar um link) antes da instalacao e rodar codigo como root.
TmpDir=$(mktemp -d)
trap 'rm -rf "$TmpDir"' EXIT

apt-get update
apt-get -y install curl

LogPath="/var/log/monitaris/Agent_Install.log"

mkdir -p /var/log/monitaris
Args=( "$@" )
ArgLength=${#Args[@]}

for (( i=0; i<${ArgLength}; i+=2 ));
do
    if [ "${Args[$i]}" = "--uninstall" ]; then
        systemctl stop monitaris-agent
        rm -r -f $InstallDir
        rm -f /etc/systemd/system/monitaris-agent.service
        systemctl disable --now "$OldService" 2>/dev/null
        rm -rf "$OldInstallDir"
        rm -f "/etc/systemd/system/$OldService.service"
        systemctl daemon-reload
        exit
    elif [ "${Args[$i]}" = "--path" ]; then
        UpdatePackagePath="${Args[$i+1]}"
    fi
done

apt-get update

apt-get -y install libx11-dev
apt-get -y install libxrandr-dev
apt-get -y install unzip
apt-get -y install libc6-dev
apt-get -y install libxtst-dev
apt-get -y install xclip
apt-get -y install jq


ConnectionFile="$InstallDir/ConnectionInfo.json"
Migrating=false
if [ -f "$OldInstallDir/ConnectionInfo.json" ]; then
    Migrating=true
    if [ ! -f "$ConnectionFile" ]; then
        echo "Agente com o nome antigo encontrado: o computador continua com o mesmo ID no painel." | tee -a $LogPath
        ConnectionFile="$OldInstallDir/ConnectionInfo.json"
    fi
fi

if [ -f "$ConnectionFile" ]; then
    SavedGUID=`cat "$ConnectionFile" | jq -r '.DeviceID'`
    SavedAgentKey=`cat "$ConnectionFile" | jq -r '.AgentKey // ""'`
     if [[ "$SavedGUID" != "null" && -n "$SavedGUID" ]]; then
        GUID="$SavedGUID"
    fi
fi

if [ -z "$UpdatePackagePath" ]; then
    echo  "Downloading client." | tee -a $LogPath
    wget -q -O "$TmpDir/Monitaris-Linux.zip" "$HostName/Content/Monitaris-Linux.zip"
else
    echo  "Copying install files." | tee -a $LogPath
    cp "$UpdatePackagePath" "$TmpDir/Monitaris-Linux.zip"
    rm -f "$UpdatePackagePath"
fi

# Confere o pacote ANTES de apagar a versao atual: um download cortado nao pode deixar o computador sem agente.
if ! unzip -l "$TmpDir/Monitaris-Linux.zip" 2>/dev/null | grep -q ' Monitaris_Agent$'; then
    echo "Pacote invalido. Nada foi alterado: o agente atual continua instalado." | tee -a $LogPath
    exit 1
fi

rm -r -f $InstallDir
rm -f /etc/systemd/system/monitaris-agent.service
mkdir -p $InstallDir

unzip -q -o "$TmpDir/Monitaris-Linux.zip" -d "$InstallDir"
# Copia do executavel com o nome antigo, que so existe para os agentes antigos aceitarem a atualizacao.
rm -f "$InstallDir"/Remotely_Agent*
rm -rf "$TmpDir"
chmod +x $InstallDir/Monitaris_Agent
chmod +x $InstallDir/Desktop/Monitaris_Desktop


connectionInfo="{
    \"DeviceID\":\"$GUID\", 
    \"Host\":\"$HostName\",
    \"OrganizationID\": \"$Organization\",
    \"ServerVerificationToken\":\"\",
    \"AgentKey\":\"$SavedAgentKey\",
    \"EnrollGroupId\":\"$EnrollGroupId\",
    \"EnrollTags\":\"$EnrollTags\"
}"

echo "$connectionInfo" > $InstallDir/ConnectionInfo.json


echo Creating service. | tee -a $LogPath

serviceConfig="[Unit]
Description=The Monitaris agent used for remote access.

[Service]
WorkingDirectory=$InstallDir
ExecStart=$InstallDir/Monitaris_Agent
Restart=always
StartLimitIntervalSec=0
RestartSec=10

[Install]
WantedBy=graphical.target"

echo "$serviceConfig" > /etc/systemd/system/monitaris-agent.service

systemctl daemon-reload
systemctl enable monitaris-agent

if [ "$Migrating" = true ]; then
    # Na atualizacao automatica este script roda DENTRO do servico antigo: parar o servico mataria o
    # script no meio. A troca vai para uma unidade separada, que volta ao antigo se o novo nao subir.
    SwitchScript="$InstallDir/switch-from-remotely.sh"
    cat > "$SwitchScript" <<SWITCH
#!/bin/bash
systemctl stop $OldService
systemctl restart monitaris-agent
good=0
for i in \$(seq 1 90); do
    if systemctl is-active --quiet monitaris-agent && pgrep -x Monitaris_Agent > /dev/null; then
        good=\$((good + 1))
    else
        good=0
    fi
    [ "\$good" -ge 15 ] && break
    sleep 1
done
if [ "\$good" -ge 15 ]; then
    systemctl disable $OldService
    rm -rf "$OldInstallDir"
    rm -f /etc/systemd/system/$OldService.service
    systemctl daemon-reload
    echo "Migracao do Remotely para o Monitaris concluida." >> $LogPath
else
    echo "O agente novo nao subiu. Voltando para o agente anterior." >> $LogPath
    systemctl disable --now monitaris-agent
    cp -f "$InstallDir/ConnectionInfo.json" "$OldInstallDir/ConnectionInfo.json"
    systemctl start $OldService
fi
rm -f "$SwitchScript"
SWITCH
    chmod 700 "$SwitchScript"
    systemd-run --collect --unit=monitaris-switch /bin/bash "$SwitchScript"
else
    systemctl restart monitaris-agent
fi

echo Install complete. | tee -a $LogPath
