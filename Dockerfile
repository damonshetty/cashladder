FROM node:22-alpine AS ui
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Desk.Api/Desk.Api.csproj -c Release -o /out
RUN dotnet run --project src/Desk.Backtest/Desk.Backtest.csproj -c Release -- /out/artifacts

FROM mcr.microsoft.com/dotnet/aspnet:8.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out /app
COPY --from=ui /web/dist/desk-web/browser /app/wwwroot
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
ENV ConnectionStrings__App=Data Source=/data/desk.db
ENV Explainer__Provider=Template
EXPOSE 8080
ENTRYPOINT ["dotnet", "Desk.Api.dll"]
