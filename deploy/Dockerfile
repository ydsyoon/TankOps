# 단일 Dockerfile 로 이미지를 만든다:  --build-arg APP=Web | Worker | FieldSim | MockErp
# syntax=docker/dockerfile:1
ARG APP=Web

FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS build
ARG APP
WORKDIR /src
# 복원 레이어 캐시: 프로젝트 파일과 공통 빌드 설정만 먼저 복사
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/TankOps.Domain/TankOps.Domain.csproj src/TankOps.Domain/
COPY src/TankOps.Application/TankOps.Application.csproj src/TankOps.Application/
COPY src/TankOps.Infrastructure/TankOps.Infrastructure.csproj src/TankOps.Infrastructure/
COPY src/TankOps.ServiceDefaults/TankOps.ServiceDefaults.csproj src/TankOps.ServiceDefaults/
COPY src/TankOps.Web/TankOps.Web.csproj src/TankOps.Web/
COPY src/TankOps.Worker/TankOps.Worker.csproj src/TankOps.Worker/
COPY src/TankOps.FieldSim/TankOps.FieldSim.csproj src/TankOps.FieldSim/
COPY src/TankOps.MockErp/TankOps.MockErp.csproj src/TankOps.MockErp/
RUN dotnet restore src/TankOps.${APP}/TankOps.${APP}.csproj
COPY db/ db/
COPY src/ src/
RUN dotnet publish src/TankOps.${APP}/TankOps.${APP}.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1 AS final
ARG APP
ENV APP_DLL=TankOps.${APP}.dll \
    TZ=Asia/Seoul \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
# Web 은 PDF(송장·정산서)에 한글 글꼴이 필요하다(QuestPDF). 다른 이미지는 설치하지 않는다.
RUN if [ "$APP" = "Web" ]; then \
      apt-get update && apt-get install -y --no-install-recommends fontconfig fonts-nanum && rm -rf /var/lib/apt/lists/*; \
    fi
WORKDIR /app
COPY --from=build /app .
# 기본 제공 비루트 사용자(app, UID 1654)로 실행
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
