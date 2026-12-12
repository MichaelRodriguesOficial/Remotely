#!/bin/bash
HostName=
Organization=
# Grupo e tags escolhidos em "Instalar agente" (o servidor preenche; o agente manda na primeira conexão).
EnrollGroupId=
EnrollTags=
GUID=$(cat /proc/sys/kernel/random/uuid)
UpdatePackagePath=""
InstallDir="/usr/local/bin/Remotely"
# Pasta temporaria nova e so do root: em /tmp com nome fixo, outro usuario poderia trocar o pacote
# (ou criar um link) antes da instalacao e rodar codigo como root.
TmpDir=$(mktemp -d)
trap 'rm -rf "$TmpDir"' EXIT

apt-get update
apt-get -y install curl

LogPath="/var/log/remotely/Agent_Install.log"

mkdir -p /var/log/remotely
Args=( "$@" )
ArgLength=${#Args[@]}

for (( i=0; i<${ArgLength}; i+=2 ));
do
    if [ "${Args[$i]}" = "--uninstall" ]; then
        systemctl stop remotely-agent
        rm -r -f $InstallDir
        rm -f /etc/systemd/system/remotely-agent.service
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


if [ -f "$InstallDir/ConnectionInfo.json" ]; then
    SavedGUID=`cat "$InstallDir/ConnectionInfo.json" | jq -r '.DeviceID'`
    SavedAgentKey=`cat "$InstallDir/ConnectionInfo.json" | jq -r '.AgentKey // ""'`
     if [[ "$SavedGUID" != "null" && -n "$SavedGUID" ]]; then
        GUID="$SavedGUID"
    fi
fi

rm -r -f $InstallDir
rm -f /etc/systemd/system/remotely-agent.service

mkdir -p $InstallDir

if [ -z "$UpdatePackagePath" ]; then
    echo  "Downloading client." | tee -a $LogPath
    wget -q -O "$TmpDir/Remotely-Linux.zip" "$HostName/Content/Remotely-Linux.zip"
else
    echo  "Copying install files." | tee -a $LogPath
    cp "$UpdatePackagePath" "$TmpDir/Remotely-Linux.zip"
    rm -f "$UpdatePackagePath"
fi

unzip -o "$TmpDir/Remotely-Linux.zip" -d "$InstallDir"
rm -rf "$TmpDir"
chmod +x $InstallDir/Remotely_Agent
chmod +x $InstallDir/Desktop/Remotely_Desktop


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
Description=The Remotely agent used for remote access.

[Service]
WorkingDirectory=$InstallDir
ExecStart=$InstallDir/Remotely_Agent
Restart=always
StartLimitIntervalSec=0
RestartSec=10

[Install]
WantedBy=graphical.target"

echo "$serviceConfig" > /etc/systemd/system/remotely-agent.service

systemctl enable remotely-agent
systemctl restart remotely-agent

echo Install complete. | tee -a $LogPath
