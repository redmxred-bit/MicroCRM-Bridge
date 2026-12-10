FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY publish/ ./
ENV ASPNETCORE_URLS=http://+:8080
ENV BROKER_DATA_PATH=/var/lib/microcrm/manager-store.json
RUN mkdir -p /var/lib/microcrm && chown -R app:app /var/lib/microcrm /app
VOLUME ["/var/lib/microcrm"]
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "MicroCRM.Broker.dll"]
