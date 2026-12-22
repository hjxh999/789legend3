# 789传奇3 服务端镜像
# 用法：把发布好的服务端程序（Server.dll / Library.dll / Server / Web / wwwroot / 各种依赖 dll）放到同目录的 app/ 下，然后：
#   docker build -t 789legend3-server:3.0.0.169 .
FROM mcr.microsoft.com/dotnet/aspnet:8.0
LABEL org.opencontainers.image.title="789Legend3 Server" \
      org.opencontainers.image.description="789传奇3 (Legend of Mir 3 / Zircon) server" \
      org.opencontainers.image.version="3.0.0.169-C300" \
      org.opencontainers.image.source="https://github.com/hjxh999/789legend3"
WORKDIR /zircon
COPY app/ /zircon/
ENV TZ=Asia/Shanghai
EXPOSE 7000 7080
ENTRYPOINT ["./Server"]