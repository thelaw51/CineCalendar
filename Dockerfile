FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Publish for the target platform only, so the image doesn't carry native SQLite builds for every OS and CPU.
ARG TARGETARCH
RUN echo "linux-$([ "$TARGETARCH" = arm64 ] && echo arm64 || echo x64)" > /tmp/rid

# Restore from project files only, so the package layer is cached until a dependency changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/CineCalendar/CineCalendar.csproj src/CineCalendar/
RUN dotnet restore src/CineCalendar -r $(cat /tmp/rid)

COPY src/ src/

# VERSION is only passed for v* tag builds; other builds keep the version in Directory.Build.props.
ARG VERSION=
ARG SOURCE_REVISION=
RUN dotnet publish src/CineCalendar -c Release -r $(cat /tmp/rid) --self-contained false -o /app \
        ${VERSION:+-p:Version=$VERSION} -p:SourceRevisionId=$SOURCE_REVISION

FROM mcr.microsoft.com/dotnet/aspnet:11.0

# The image's non-root user is UID 1654. A bind-mounted /data must be writable by that UID (see README).
RUN mkdir -p /data && chown "$APP_UID:$APP_UID" /data

WORKDIR /app
COPY --from=build /app .
COPY --chmod=755 docker/entrypoint.sh /usr/local/bin/entrypoint.sh
USER $APP_UID

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataDirectory=/data
EXPOSE 8080
VOLUME /data

ENTRYPOINT ["entrypoint.sh"]
