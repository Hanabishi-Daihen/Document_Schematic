# Control Drawings — เว็บเซิร์ฟเวอร์สำหรับรันบน QNAP (Container Station)
# build บน GitHub Actions แล้วเผยแพร่ที่ ghcr.io/hanabishi-daihen/document_schematic (amd64 และ arm64)

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ src/
RUN dotnet publish src/ControlDrawings.Web -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
# /share = shared folder control-ds (mount แบบอ่านอย่างเดียว :ro), /config = การตั้งค่า
ENV ASPNETCORE_HTTP_PORTS=8080 \
    SHARE_ROOT=/share \
    CONFIG_DIR=/config \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
VOLUME ["/config"]
EXPOSE 8080
ENTRYPOINT ["dotnet", "ControlDrawings.Web.dll"]
