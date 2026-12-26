#!/bin/sh
# Starts the app, or manages accounts: docker exec -it cinecalendar entrypoint.sh users add you@example.com
set -e
cd /app
exec dotnet CineCalendar.dll "$@"
