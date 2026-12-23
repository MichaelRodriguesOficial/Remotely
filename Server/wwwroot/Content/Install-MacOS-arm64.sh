#!/bin/bash

HostName=
Organization=
# Grupo e tags escolhidos em "Instalar agente" (o servidor preenche; o agente manda na primeira conexão).
EnrollGroupId=
EnrollTags=
GUID="$(uuidgen)"
UpdatePackagePath=""
InstallDir="/usr/local/bin/Monitaris"
# Ate a v1.73.1 o programa se chamava Remotely: o agente antigo e migrado com o mesmo ID e a mesma chave.
OldInstallDir="/usr/local/bin/Remotely"
OldPlist="/Library/LaunchDaemons/remotely-agent.plist"
OldLabel="com.translucency.remotely-agent"
LogPath="/var/log/monitaris/Agent_Install.log"

mkdir -p /var/log/monitaris

Args=( "$@" )
ArgLength=${#Args[@]}

for (( i=0; i<${ArgLength}; i+=2 ));
do
    if [ "${Args[$i]}" = "--uninstall" ]; then
        sudo launchctl bootout system /Library/LaunchDaemons/monitaris-agent.plist
        rm -r -f $InstallDir/
        rm -f /Library/LaunchDaemons/monitaris-agent.plist
        sudo launchctl bootout system "$OldPlist" 2>/dev/null
        rm -rf "$OldInstallDir"
        rm -f "$OldPlist"
        exit
    elif [ "${Args[$i]}" = "--path" ]; then
        UpdatePackagePath="${Args[$i+1]}"
    fi
done


# Install Homebrew

if [[ -n "$SUDO_USER" && "$SUDO_USER" != "root" ]]; then
    su - $SUDO_USER -c '/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"'
fi

Owner=$(ls -l /usr/local/bin/brew | awk '{print $3}')

su - $Owner -c "brew update"

# Install other dependencies
su - $Owner -c "brew install curl"
su - $Owner -c "brew install jq"


ConnectionFile="$InstallDir/ConnectionInfo.json"
if [ ! -f "$ConnectionFile" ] && [ -f "$OldInstallDir/ConnectionInfo.json" ]; then
    ConnectionFile="$OldInstallDir/ConnectionInfo.json"
fi

if [ -f "$ConnectionFile" ]; then
    SavedGUID=`su - $Owner -c "cat '$ConnectionFile' | jq -r '.DeviceID'"`
    SavedAgentKey=`su - $Owner -c "cat '$ConnectionFile' | jq -r '.AgentKey // \"\"'"`
    if [[ "$SavedGUID" != "null" && -n "$SavedGUID" ]]; then
        GUID="$SavedGUID"
    fi
fi

rm -r -f /Applications/Monitaris
rm -f /Library/LaunchDaemons/monitaris-agent.plist

mkdir -p $InstallDir
chmod -R 755 $InstallDir

if [ -z "$UpdatePackagePath" ]; then
    echo  "Downloading client..." >> /var/log/Monitaris_Install.log
    curl -fsSL "$HostName/Content/Monitaris-MacOS-arm64.zip" --output "$InstallDir/Monitaris-MacOS-arm64.zip"
else
    echo  "Copying install files..." >> /var/log/Monitaris_Install.log
    cp "$UpdatePackagePath" $InstallDir/Monitaris-MacOS-arm64.zip
    rm -f "$UpdatePackagePath"
fi

unzip -o $InstallDir/Monitaris-MacOS-arm64.zip -d $InstallDir
rm -f $InstallDir/Monitaris-MacOS-arm64.zip
rm -f $InstallDir/Remotely_Agent*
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



plistFile="<?xml version=\"1.0\" encoding=\"UTF-8\"?>
<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">
<plist version=\"1.0\">
<dict>
    <key>Label</key>
    <string>com.monitaris.agent</string>
    <key>ProgramArguments</key>
    <array>
        <string>$InstallDir/Monitaris_Agent</string>
    </array>
    <key>KeepAlive</key>
    <true/>
</dict>
</plist>"
echo "$plistFile" > "/Library/LaunchDaemons/monitaris-agent.plist"


sudo launchctl bootstrap system /Library/LaunchDaemons/monitaris-agent.plist
sudo launchctl kickstart -k system/com.monitaris.agent

# O agente antigo sai so depois que o novo estiver rodando. Encerrar o servico antigo fica por ultimo:
# na atualizacao automatica este script foi aberto por ele e pode ser encerrado junto.
if [ -f "$OldPlist" ]; then
    sleep 15
    if pgrep -x Monitaris_Agent > /dev/null; then
        rm -f "$OldPlist"
        rm -rf "$OldInstallDir"
        sudo launchctl bootout "system/$OldLabel"
    else
        echo "O agente novo nao subiu. O agente anterior continua instalado." | tee -a "$LogPath"
        sudo launchctl bootout system/com.monitaris.agent
        rm -f /Library/LaunchDaemons/monitaris-agent.plist
    fi
fi
