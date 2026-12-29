FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Booking.Web/Booking.Web.csproj src/Booking.Web/packages.lock.json src/Booking.Web/
RUN dotnet restore src/Booking.Web
COPY src/ src/
RUN dotnet publish src/Booking.Web -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /keys && chown $APP_UID /keys
# Run as the image's unprivileged user.
USER $APP_UID
ENTRYPOINT ["dotnet", "Booking.Web.dll"]
