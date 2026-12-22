#!/usr/bin/env bash
# 789传奇3 服务端一键部署（Linux / 群晖 / 飞牛 / 树莓派 通用）
set -e
cd "$(dirname "$0")"

if [ ! -d ./datas ]; then
  mkdir -p ./datas
  echo "[提示] datas 目录是新建的空目录，需要把 03_数据库 里的内容拷进去，否则没有数据库和配置。"
fi

echo "== 拉取/加载镜像 =="
if [ -f "../01_服务端镜像/789legend3-server-3.0.0.169-$(uname -m | sed 's/x86_64/amd64/;s/aarch64/arm64/').tar.gz" ]; then
  gunzip -c "../01_服务端镜像/789legend3-server-3.0.0.169-$(uname -m | sed 's/x86_64/amd64/;s/aarch64/arm64/').tar.gz" | docker load
else
  docker pull hjxh/789legend3-server:3.0.0.169
fi

echo "== 启动 =="
docker compose up -d
sleep 5
docker compose ps
echo "游戏端口: $(grep -o '"[0-9]*:7000"' docker-compose.yml | tr -d '\":')  后台: http://<本机IP>:$(grep -o '"[0-9]*:7080"' docker-compose.yml | tr -d '\":')"