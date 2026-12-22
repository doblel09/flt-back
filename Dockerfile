FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json* Directory.Build.props Flt.slnx ./
COPY src/Flt.Domain/Flt.Domain.csproj src/Flt.Domain/
COPY src/Flt.Application/Flt.Application.csproj src/Flt.Application/
COPY src/Flt.Emails/Flt.Emails.csproj src/Flt.Emails/
COPY src/Flt.Infrastructure/Flt.Infrastructure.csproj src/Flt.Infrastructure/
COPY src/Flt.Api/Flt.Api.csproj src/Flt.Api/
RUN dotnet restore src/Flt.Api/Flt.Api.csproj
COPY src/ src/
RUN dotnet publish src/Flt.Api/Flt.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Flt.Api.dll"]
