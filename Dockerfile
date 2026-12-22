FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/IRP.Api/IRP.Api.csproj src/IRP.Api/
RUN dotnet restore src/IRP.Api/IRP.Api.csproj
COPY src/IRP.Api/ src/IRP.Api/
RUN apt-get update && apt-get install -y --no-install-recommends python3 ca-certificates && rm -rf /var/lib/apt/lists/*
COPY scripts/download-fonts.py /tmp/download-fonts.py
RUN python3 /tmp/download-fonts.py src/IRP.Api/wwwroot/fonts
RUN dotnet publish src/IRP.Api/IRP.Api.csproj -c Release -o /app/publish --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet","IRP.Api.dll"]
