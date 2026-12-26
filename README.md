# CineCalendar

What's on at your local Cineworld, by day. Cineworld's own app makes you pick a film and then shows its dates. This does the reverse: tap a day and see every film showing.

It's a small self-hosted web app built for a phone's home screen. Listings come from [showtimes-api.com](https://showtimes-api.com) and are stored in SQLite, so pages load without waiting for anything. It isn't connected to Cineworld.

.NET 11, Blazor static server rendering, MudBlazor, EF Core on SQLite. One container.

## Setting it up on TrueNAS

CineCalendar runs as a custom app on TrueNAS 24.10 or later, the versions whose apps use Docker. These steps are written for a person or a coding agent with a shell on the server. You don't need to clone or build anything. For other Docker hosts, see [Deploying with Portainer](#deploying-with-portainer).

If you're an agent, ask the owner these first:

- Which pool and dataset should hold the app? Look at where the other apps keep their data and suggest something like it.
- Which hostname will it have, and does a Cloudflare Tunnel already run here?
- Do they want Pocket ID now? It can wait.

The owner should type the API token and the password themselves, so neither ends up in a chat log.

1. Check that the host is `x86_64`, the only architecture the image is built for, that port 8095 is free, and that the image can be pulled. If the pull is denied, the first build on `main` hasn't finished or the package is still private on GitHub.

   ```bash
   uname -m
   sudo ss -ltnp | grep ':8095 ' || echo "8095 is free"
   sudo docker pull ghcr.io/thelaw51/cinecalendar:latest
   ```

2. Create a dataset in the TrueNAS web interface with the **Generic** preset, such as `tank/apps/cinecalendar`. Don't use the system disk, because updates replace it. Then set `APP` to the dataset's path and fill it. The container runs as UID 1654, not as TrueNAS's `apps` user, so it has to own the data folder:

   ```bash
   APP=/mnt/tank/apps/cinecalendar
   sudo mkdir -p "$APP/data" && sudo chown -R 1654:1654 "$APP/data"
   sudo curl -fsSL -o "$APP/docker-compose.yml" https://raw.githubusercontent.com/thelaw51/CineCalendar/main/docker-compose.yml
   sudo sed -i "s|/path/to/cinecalendar/data|$APP/data|" "$APP/docker-compose.yml"
   ```

3. Create the settings file. Replace `cinema.example.com` with the real hostname and `192.168.1.10` with the server's LAN address. The app answers only the names listed here.

   ```bash
   printf '%s\n' 'CINECALENDAR_API_TOKEN=' 'CINECALENDAR_ALLOWED_HOSTS=cinema.example.com;localhost;192.168.1.10' | sudo sh -c 'umask 077; cat > "$1"' sh "$APP/.env"
   ```

   Then have the owner add the token after `CINECALENDAR_API_TOKEN=` with `sudo nano` and the full path of that file.

4. Create the app. In the web interface, go to **Apps > Discover Apps**, open the three-dot menu and choose **Install via YAML**. Name it `cinecalendar` and paste this, with your own path:

   ```yaml
   include:
     - /mnt/tank/apps/cinecalendar/docker-compose.yml
   services: {}
   ```

   The included file reads the `.env` next to it, so the token never goes into the TrueNAS app settings. The same thing from a shell:

   ```bash
   sudo midclt call -j app.create "{\"custom_app\": true, \"app_name\": \"cinecalendar\", \"custom_compose_config\": {\"include\": [\"$APP/docker-compose.yml\"], \"services\": {}}}"
   ```

5. Check it. The health check should print `Healthy`.

   ```bash
   curl -fsS --retry 10 --retry-delay 2 --retry-all-errors http://localhost:8095/health
   sudo docker logs cinecalendar
   ```

   Within a minute the log should say `Cinema list updated` and `Listings updated for Weston Supermare`. If it doesn't, see [Troubleshooting](#troubleshooting). Don't delete the data folder to start again. It holds the count of API requests used this week.

6. Have the owner create their account in their own terminal. The command asks for a password of at least 12 characters, so it needs a real one:

   ```bash
   sudo docker exec -it cinecalendar entrypoint.sh users add you@example.com
   ```

7. Follow [Cloudflare Tunnel](#cloudflare-tunnel). If cloudflared runs as an app or container, `localhost` there means its own container, so point the tunnel at the server's LAN address.

8. Open the hostname, sign in, and check that today's films appear. Leave sign-in on. Only the owner should turn it off, after reading [Cloudflare Access](#cloudflare-access).

After changing `.env`, apply it with `sudo midclt call -j app.redeploy cinecalendar`. Restarting the container isn't enough, because it keeps the old values.

To update, take a snapshot of the dataset, then run `sudo midclt call -j app.pull_images cinecalendar '{"redeploy": true}'`. Migrations run at startup and only go forwards. The data folder also holds the keys that sign the login cookie, so treat backups as secrets.

### Troubleshooting

| What you see | Cause |
|---|---|
| `400 Bad Request` | The hostname isn't in `CINECALENDAR_ALLOWED_HOSTS`. Names are separated by semicolons, with no port. |
| The app keeps restarting and the log says `unable to open database file` | UID 1654 can't write to the data folder. Repeat the `chown`, and check that the dataset's ACL doesn't block it. |
| TrueNAS says `Failed 'up' action` | `/var/log/app_lifecycle.log` has the reason. |
| No `Listings updated` line and no error | The token is missing. The app's main page says so once you sign in. |
| `Listings update failed` | The log line has the reason. The app retries by itself after an hour. After correcting a token, redeploy, and it tries at once. |

## Deploying with Portainer

You need a free API token from [showtimes-api.com](https://showtimes-api.com). The free plan is for personal, non-commercial use.

The image is `ghcr.io/thelaw51/cinecalendar`. After the very first build, open the package on GitHub and check that its visibility is **Public**, or Portainer can't pull it.

1. Create the data folder. The container runs as UID 1654, not root, so it has to own the folder:

   ```bash
   sudo mkdir -p /path/to/cinecalendar/data
   sudo chown -R 1654:1654 /path/to/cinecalendar/data
   ```

   Keep it on local disk. SQLite locking isn't reliable over SMB or NFS.

2. Paste [`docker-compose.yml`](docker-compose.yml) into a new stack, replace the `/path/to/...` folder, and set the stack's environment variables:

   | Variable | Default | Meaning |
   |---|---|---|
   | `CINECALENDAR_API_TOKEN` | none | Your showtimes-api.com token. Required. |
   | `CINECALENDAR_ALLOWED_HOSTS` | `*` | Host names the app answers, e.g. `cinema.example.com;docker-host.lan`. Set it before exposing the app. |
   | `CINECALENDAR_PORT` | `8095` | Host port |
   | `CINECALENDAR_TAG` | `latest` | Image tag. Every build of `main` is also tagged `sha-<first 7 characters of the commit>`. |
   | `CINECALENDAR_OIDC_AUTHORITY`, `_CLIENT_ID`, `_CLIENT_SECRET` | none | [Pocket ID](#pocket-id), optional |

3. Create your account. There is no sign-up page. The command asks for a password of at least 12 characters:

   ```bash
   docker exec -it cinecalendar entrypoint.sh users add you@example.com
   ```

The first listings arrive within about 30 seconds of starting.

To update, back up the data folder, then re-pull the image and update the stack. Migrations run at startup and only go forwards. The data folder also holds the keys that sign the login cookie, so treat backups as secrets.

## Cloudflare Tunnel

1. Add a public hostname to your tunnel that points at `http://<docker-host>:8095`.
2. Set `CINECALENDAR_ALLOWED_HOSTS` to that hostname, plus any name you use on the LAN.
3. Turn on **Always Use HTTPS** and **HSTS** for the domain.
4. Add a rate-limiting rule for `POST /account/login`, for example 10 a minute per IP. Five wrong passwords lock an account for 15 minutes, so without the rule anyone who knows your email could keep password sign-in locked.

The app trusts `X-Forwarded-Proto` from private addresses. If cloudflared reaches it from a public one, set `ForwardedHeaders__KnownNetworks__0` to that address's CIDR block.

## Adding it to an iPhone home screen

1. Open the app's address in Safari and sign in.
2. Tap Share, then **Add to Home Screen**, then **Add**.
3. Open it from the new icon. It runs full screen, starts on today, and asks you to sign in once more, because iOS keeps home screen apps' cookies separate from Safari's.

You stay signed in for 90 days after your last visit. If you ever change the icon or name, remove the icon and add it again, since iOS keeps the old copy.

## Signing in

**Settings** in the app has up to three choices:

- **Password or Pocket ID.** The default.
- **Pocket ID only.** Appears once Pocket ID is configured. You have to sign in with it once before you can choose it, so you can't lock yourself out.
- **Off.** For when something in front of the app already asks for a login. Anyone who can reach the app another way, such as `http://<docker-host>:8095` on your LAN, gets straight in and can change these settings.

If you get locked out, turn passwords back on or set a new one from a shell:

```bash
docker exec -it cinecalendar entrypoint.sh users require-password
docker exec -it cinecalendar entrypoint.sh users reset-password you@example.com
```

### Pocket ID

Any OpenID Connect provider works the same way.

1. In Pocket ID, add an OIDC client with the callback URL `https://<your hostname>/signin-oidc`.
2. Set `CINECALENDAR_OIDC_AUTHORITY` to Pocket ID's address (`https://id.example.com`), and the client ID and secret it gave you. Update the stack.
3. Sign in with **Continue with Pocket ID**.

Pocket ID never creates accounts here. The first time, its verified email has to match one made with `users add`. After that the two are linked by Pocket ID's user ID, and no other Pocket ID user can use that account. `users reset-password` removes the link.

### Cloudflare Access

Put Access in front of the hostname, check that it asks for a login, make sure `CINECALENDAR_ALLOWED_HOSTS` is set (without it, a malicious web page opened on your LAN could reach the open app), and then choose **Off** in Settings. If the home screen icon comes out blank, add an Access application for `/icons/*` and `/manifest.webmanifest` with a Bypass policy. Neither holds anything private.

## How syncing works

A background service makes every API call. Pages only read SQLite.

- Listings refresh once a day after 6am UK time, for cinemas someone has looked at in the last 14 days. The cinema list refreshes weekly. A newly picked cinema is fetched straight away.
- The free plan allows 200 requests in any 7 days. Every request is logged in SQLite before it's sent, and the app stops at 190, or sooner if the API reports that fewer are left.
- One refresh of Weston-super-Mare costs about 10 requests, and the biggest cinemas about 22. The default cinema's daily refresh is protected, so other cinemas may wait a day or more when the week's requests run low. The page says so when that happens.
- Everything is fetched before old listings are replaced. If anything fails, the old ones stay and the app waits an hour, then twice as long after each further failure, up to a day.
- Avoid using the same API account elsewhere: every token shares the 200 requests.

The default cinema is Weston-super-Mare. To change it, set `Showtimes__DefaultCinemaId` to the cinema's ID in showtimes-api.com.

Two limits come from the data. Subtitles are only listed for foreign-language films and operas, because the free plan leaves out captioned and accessible screenings. And Cineworld publishes most films only a week or two ahead, so later days look sparse.

## Development

Needs the .NET 11 SDK.

```bash
dotnet test

# Made-up listings, so nothing counts against your quota
dotnet run tools/FakeApi.cs
Showtimes__BaseUrl=http://localhost:5239/v5 Showtimes__ApiToken=fake dotnet run --project src/CineCalendar

# Real listings
dotnet user-secrets set "Showtimes:ApiToken" "<token>" --id cinecalendar
dotnet run --project src/CineCalendar
```

The app is then at http://localhost:5238 and keeps its data in `.local/data`. Create a user with `dotnet run --project src/CineCalendar -- users add you@example.com`.

Test fixtures are made up. Real API responses belong in `.local/fixtures`, which git ignores; if they're there, one extra test syncs them.

After changing the model: `dotnet tool restore`, then `dotnet ef migrations add <Name> -p src/CineCalendar -o Data/Migrations`.
