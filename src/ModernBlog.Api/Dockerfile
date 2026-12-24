FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ModernBlog.Core/ModernBlog.Core.csproj ModernBlog.Core/
COPY src/ModernBlog.Api/ModernBlog.Api.csproj ModernBlog.Api/
RUN dotnet restore ModernBlog.Api/ModernBlog.Api.csproj
COPY src/ModernBlog.Core/ ModernBlog.Core/
COPY src/ModernBlog.Api/ ModernBlog.Api/
RUN dotnet publish ModernBlog.Api/ModernBlog.Api.csproj -c Release --no-restore -o /publish -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish/ ./
RUN mkdir -p /app/Data && chown app:app /app/Data
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "ModernBlog.Api.dll"]
