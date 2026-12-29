# Rational Live

Lets us send push notifications to our customers' phones (Android and iPhone).

| Folder | What it is |
|---|---|
| `mobile/` | The app: log in, message list, message view. Expo / React Native, TypeScript. |
| `server/` | Customer accounts, messages and push sending. ASP.NET Core (.NET 10) with SQLite. |

    our program (VB6) --HTTPS--> server --> Expo push service --> Apple / Google --> phone

**This repository is public. Never commit API keys, passwords or the database.**

## Server

Needs the .NET 10 SDK. `Admin:ApiKey` is our secret for the admin calls: at least 32 random characters,
set as the environment variable `Admin__ApiKey`. The server does not start without it.

PowerShell:

    cd server
    $env:Admin__ApiKey = "<at least 32 random characters>"
    dotnet run --project src/RationalLive.Server --urls http://0.0.0.0:5243

Tests: `dotnet test` in `server/`.

Other settings (environment variables):

| Name | Purpose |
|---|---|
| `ConnectionStrings__Default` | Database, default `Data Source=rational-live.db`. Created and upgraded on start. Back this file up. |
| `Expo__AccessToken` | Needed only if "enhanced security for push" is turned on in the Expo account. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Set to `true` only behind a reverse proxy, so that login throttling sees the real addresses. |

In production the server must be reached over **HTTPS**, and must be able to reach `https://exp.host`.
Run a single instance: the push queue and login throttling assume one.
After changing `Data.cs`: `dotnet tool restore`, then `dotnet ef migrations add <Name>` in `src/RationalLive.Server`.

### Admin calls

Send the header `X-Api-Key: <key>` and JSON. Errors come back as `{"error": "..."}`.

| Call | Body |
|---|---|
| `POST /api/admin/customers` | `{"username", "password", "displayName"}` |
| `GET /api/admin/customers` | |
| `PUT /api/admin/customers/{username}` | Any of `{"password", "displayName", "isActive"}`. A new password or `isActive: false` logs out all of the customer's phones. |
| `POST /api/admin/notifications` | See below |
| `GET /api/admin/notifications/{id}` | Shows delivery counts and how many customers have read it |

    POST /api/admin/notifications
    {
      "usernames": ["acme"],          or   "all": true
      "title": "Order ready",
      "body": "Order 1042 is ready for collection.",
      "reference": "order-1042-ready"      optional
    }

`reference` makes retrying safe: a second call with the same reference sends nothing and answers `"duplicate": true`.
Usernames that do not exist or are blocked are listed in `unknownUsernames`; the others still get the message.

Notification texts pass through Expo, Apple and Google, so do not put confidential data in them.

## App

    cd mobile
    npm install
    copy .env.example .env.local     (and put the server address in it)
    npx expo start

The screens can be tried in Expo Go. Pushes need our own build on a real phone:

1. Create an Expo account, then `npx eas-cli@latest init` in `mobile/` (stores the project id in `app.json`).
2. Android: create a Firebase project and give its `google-services.json` and FCM V1 service account key to EAS.
3. iPhone: join the Apple Developer Program; EAS creates the push key.
4. `npx eas-cli@latest build`

Before the first store release, settle the app id (`com.rationallive.app` in `app.json`), which cannot be changed
afterwards, and replace the placeholder icons in `mobile/assets/`. Store builds must use an HTTPS server address.
