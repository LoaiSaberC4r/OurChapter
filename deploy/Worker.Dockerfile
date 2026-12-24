FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.*.props ./
COPY src/OurChapter.Domain/*.csproj src/OurChapter.Domain/
COPY src/OurChapter.Application/*.csproj src/OurChapter.Application/
COPY src/OurChapter.Infrastructure/*.csproj src/OurChapter.Infrastructure/
COPY src/OurChapter.Api/*.csproj src/OurChapter.Api/
COPY src/OurChapter.Worker/*.csproj src/OurChapter.Worker/
RUN dotnet restore src/OurChapter.Api && dotnet restore src/OurChapter.Worker
COPY src/ src/
COPY .editorconfig ./
RUN dotnet publish src/OurChapter.Worker -c Release --no-restore -o /publish
# Noble's FFmpeg 6 cannot demux HEIC. Use the .NET 10 Ubuntu 26.04 image
# and exercise the shipped decoder with the synthetic HEIC fixture in CI.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-resolute
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg fonts-noto-core libatomic1 && rm -rf /var/lib/apt/lists/*
ENV PLAYWRIGHT_BROWSERS_PATH=/browsers
RUN mkdir /private /keys && chown app:app /private /keys
COPY --from=build /publish/.playwright .playwright
RUN .playwright/node/linux-x64/node .playwright/package/cli.js install --with-deps --only-shell chromium
COPY --from=build /publish .
RUN chmod 0755 .playwright/node/linux-x64/node
USER $APP_UID
RUN .playwright/node/linux-x64/node .playwright/package/cli.js install --list
ENTRYPOINT ["dotnet","OurChapter.Worker.dll"]
