#!/usr/bin/env bash
# Servidor de partida en una instancia Spot de AWS que se destruye sola.
#
#   deploy/aws.sh up [version]   lanza una instancia y espera a que tenga IP
#   deploy/aws.sh status         instancias del proyecto y su IP
#   deploy/aws.sh logs [id]      salida de consola (el log del servidor va ahí)
#   deploy/aws.sh down           destruye todas las instancias del proyecto
#
# Credenciales: las del entorno. Con la bóveda de Dotrino:
#   dotrino-env run --ns aws-admin --vault dotrino -- env -u AWS_PROFILE deploy/aws.sh up
#
# La instancia se apaga (y al apagarse se borra) cuando el servidor sale por inactividad
# (IDLE_EXIT), al llegar a MAX_MINUTES pase lo que pase, o si falla cualquier paso del arranque.
set -euo pipefail

REGION="${AWS_REGION:-us-east-1}"
TYPE="${INSTANCE_TYPE:-t4g.small}"
IDLE_EXIT="${IDLE_EXIT:-1800}"
MAX_MINUTES="${MAX_MINUTES:-240}"
PORT=7777
TAG=autoball
SG_NAME=autoball-server
REPO=imdotrino/dotrino-autoball
# Las releases las compila y firma la forja (dotrino-forge, dotrino.json) y las deja en el espejo.
RELEASES=https://dotrino-deps.s3.amazonaws.com/releases/$REPO

aws() { command aws --region "$REGION" "$@"; }
die() { echo "error: $*" >&2; exit 1; }

security_group() {
  local id
  id=$(aws ec2 describe-security-groups --filters "Name=group-name,Values=$SG_NAME" \
         --query 'SecurityGroups[0].GroupId' --output text)
  if [ "$id" = "None" ] || [ -z "$id" ]; then
    id=$(aws ec2 create-security-group --group-name "$SG_NAME" \
           --description "Autoball dedicated server (UDP $PORT)" --query GroupId --output text)
    aws ec2 authorize-security-group-ingress --group-id "$id" --ip-permissions \
      "IpProtocol=udp,FromPort=$PORT,ToPort=$PORT,IpRanges=[{CidrIp=0.0.0.0/0}],Ipv6Ranges=[{CidrIpv6=::/0}]" >/dev/null
    echo "created security group $id (udp/$PORT open)" >&2
  fi
  echo "$id"
}

user_data() {
  local v="$1"
  cat <<EOF
#!/bin/bash
set -euo pipefail
# Cualquier fallo del arranque apaga la máquina: una instancia que no sirve no se queda encendida.
trap 'echo "autoball: boot failed at line \$LINENO, shutting down" > /dev/console; shutdown -h now' ERR
shutdown -h +$MAX_MINUTES "autoball: max lifetime reached"

ARCH=linux-\$(uname -m | sed 's/aarch64/arm64/;s/x86_64/x64/')
NAME=autoball-server-$v-\$ARCH.tar.gz
BASE=$RELEASES/v$v
mkdir -p /opt/autoball && cd /opt/autoball
curl -fsSL --retry 5 -o "\$NAME" "\$BASE/\$NAME"
curl -fsSL --retry 5 -o sums "\$BASE/autoball-server-$v.sha256"
grep " \$NAME\$" sums | sha256sum -c -
tar xzf "\$NAME"
useradd --system --no-create-home autoball

cat > /etc/systemd/system/autoball.service <<UNIT
[Unit]
Description=Autoball dedicated server $v
After=network-online.target
[Service]
User=autoball
ExecStart=/opt/autoball/autoball-server --port $PORT --idle-exit $IDLE_EXIT
ExecStopPost=/sbin/shutdown -h now
StandardOutput=journal+console
StandardError=journal+console
[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl start autoball
EOF
}

cmd_up() {
  local v="${1:-}"
  if [ -z "$v" ]; then
    v=$(grep -oP '(?<=<Version>)[^<]+' "$(dirname "$0")/../server/Autoball.Server.csproj")
  fi
  curl -fsI "$RELEASES/v$v/autoball-server-$v.sha256" >/dev/null \
    || die "release v$v not found in the mirror (tag it first: the forge builds it)"

  local arch=arm64
  case "$TYPE" in t4g.*|c7g.*|c8g.*|m7g.*) arch=arm64 ;; *) arch=x86_64 ;; esac
  local ami sg id ip
  ami=$(aws ssm get-parameter --name "/aws/service/ami-amazon-linux-latest/al2023-ami-kernel-default-$arch" \
          --query Parameter.Value --output text)
  sg=$(security_group)

  id=$(aws ec2 run-instances --image-id "$ami" --instance-type "$TYPE" --count 1 \
         --security-group-ids "$sg" \
         --instance-market-options 'MarketType=spot,SpotOptions={SpotInstanceType=one-time,InstanceInterruptionBehavior=terminate}' \
         --instance-initiated-shutdown-behavior terminate \
         --metadata-options HttpTokens=required \
         --user-data "$(user_data "$v")" \
         --tag-specifications "ResourceType=instance,Tags=[{Key=Name,Value=autoball-server-$v},{Key=project,Value=$TAG}]" \
         --query 'Instances[0].InstanceId' --output text)
  echo "launched $id ($TYPE spot, v$v, idle exit ${IDLE_EXIT}s, max ${MAX_MINUTES} min)" >&2
  aws ec2 wait instance-running --instance-ids "$id"
  ip=$(aws ec2 describe-instances --instance-ids "$id" --query 'Reservations[0].Instances[0].PublicIpAddress' --output text)
  echo "running: $ip:$PORT (the server needs ~30 s more to download and start)" >&2
  echo "$ip"
}

running_ids() {
  aws ec2 describe-instances --filters "Name=tag:project,Values=$TAG" "Name=instance-state-name,Values=pending,running" \
    --query 'Reservations[].Instances[].InstanceId' --output text
}

cmd_status() {
  aws ec2 describe-instances --filters "Name=tag:project,Values=$TAG" \
      "Name=instance-state-name,Values=pending,running,stopping,shutting-down" \
    --query 'Reservations[].Instances[].[InstanceId,State.Name,InstanceType,PublicIpAddress,LaunchTime]' --output table
}

cmd_logs() {
  local id="${1:-$(running_ids | awk '{print $1}')}"
  [ -n "$id" ] || die "no running instance"
  aws ec2 get-console-output --instance-id "$id" --latest --query Output --output text | grep -aE 'autoball|player|goal' || true
}

cmd_down() {
  local ids
  ids=$(running_ids)
  [ -n "$ids" ] || { echo "nothing running" >&2; return; }
  # shellcheck disable=SC2086
  aws ec2 terminate-instances --instance-ids $ids --query 'TerminatingInstances[].[InstanceId,CurrentState.Name]' --output text
}

case "${1:-}" in
  up) shift; cmd_up "$@" ;;
  status) cmd_status ;;
  logs) shift; cmd_logs "$@" ;;
  down) cmd_down ;;
  *) sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
