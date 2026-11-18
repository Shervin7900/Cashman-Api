FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/Aram.Api/Aram.Api.csproj", "src/Aram.Api/"]
COPY ["src/BaseApi/BaseApi.csproj", "src/BaseApi/"]
RUN dotnet restore "src/Aram.Api/Aram.Api.csproj"

COPY . .
RUN dotnet publish "src/Aram.Api/Aram.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Aram.Api.dll"]
