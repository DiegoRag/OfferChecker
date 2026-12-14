# Um Dockerfile para os dois processos: APP=Ofertas.Api ou APP=Ofertas.Worker
ARG APP=Ofertas.Api

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG APP
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
# Restore em camada separada: só refaz quando .csproj/props mudam.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Ofertas.Domain/*.csproj src/Ofertas.Domain/
COPY src/Ofertas.Application/*.csproj src/Ofertas.Application/
COPY src/Ofertas.Infrastructure/*.csproj src/Ofertas.Infrastructure/
COPY src/Ofertas.Api/*.csproj src/Ofertas.Api/
COPY src/Ofertas.Worker/*.csproj src/Ofertas.Worker/
RUN dotnet restore src/${APP}/${APP}.csproj
COPY src/ src/
RUN dotnet publish src/${APP}/${APP}.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG APP
ENV APP_DLL=${APP}.dll \
    ASPNETCORE_URLS=http://+:8080 \
    TZ=America/Sao_Paulo
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
