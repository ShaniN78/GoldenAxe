FROM mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim AS build
RUN apt-get update && apt-get install -y --no-install-recommends python3-pil nodejs \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY Browser/Browser.csproj Browser/
RUN dotnet restore Browser/Browser.csproj
COPY GoldenAxe/ GoldenAxe/
COPY Browser/ Browser/
RUN python3 Browser/pack.py && dotnet publish Browser/Browser.csproj --no-restore -c Release -o /out

FROM nginx:alpine
COPY Browser/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /out/wwwroot/ /usr/share/nginx/html/
