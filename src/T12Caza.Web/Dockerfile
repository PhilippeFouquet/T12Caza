FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY T12Caza.Web.csproj ./
RUN dotnet restore T12Caza.Web.csproj

COPY . ./
RUN dotnet publish T12Caza.Web.csproj --configuration Release --no-restore --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish ./
ENTRYPOINT ["dotnet", "T12Caza.Web.dll"]
