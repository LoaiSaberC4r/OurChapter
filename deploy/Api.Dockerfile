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
RUN dotnet publish src/OurChapter.Api -c Release --no-restore -o /publish
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
EXPOSE 8080
RUN mkdir /private /keys && chown app:app /private /keys
COPY --from=build /publish .
USER $APP_UID
ENTRYPOINT ["dotnet","OurChapter.Api.dll"]
