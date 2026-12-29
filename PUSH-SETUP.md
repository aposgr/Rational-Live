# Setting up real pushes

Android first: it is free and needs no approval. iPhone uses the same setup once Apple has approved the account.
Commands are for PowerShell on Windows. You need [Git](https://git-scm.com), [Node.js 22](https://nodejs.org) and the
[.NET 10 SDK](https://dotnet.microsoft.com/download).

**This repository is public.** Never commit the files from steps 2 and 3.

## 1. Expo account

Sign up at https://expo.dev, then:

    git clone https://github.com/aposgr/Rational-Live.git
    cd Rational-Live\mobile
    npm install
    npx eas-cli@latest login
    npx eas-cli@latest init

`init` writes a project id into `app.json`. It is not secret: commit and push it.

## 2. Firebase (Android pushes)

At https://console.firebase.google.com:

1. Create a project named Rational Live. Analytics is not needed.
2. Add an **Android app** with the package name `com.rationallive.app`. Download `google-services.json` into `mobile\`.
3. In **Project settings > Service accounts**, choose **Generate new private key**.
   This file is **secret**: save it outside the repository folder.

## 3. Give the Firebase key to Expo

    npx eas-cli@latest credentials --platform android

Choose the `preview` profile, then **Google Service Account**, then
**Manage your Google Service Account Key for Push Notifications (FCM V1)**, then **Set up ...**, and give the path of the
secret file from step 2.

## 4. Start the server at an address the phone can reach

With no permanent address yet, a temporary Cloudflare tunnel is enough for testing. First window, in `server\`:

    $env:Admin__ApiKey = "<at least 32 random characters>"
    dotnet run --project src/RationalLive.Server --urls http://localhost:5243

Second window:

    winget install Cloudflare.cloudflared
    cloudflared tunnel --url http://localhost:5243

It prints an address such as `https://some-words.trycloudflare.com`. Open that address with `/health` added: it must say `ok`.
Keep both windows open. The address changes whenever the tunnel restarts; the app must then be built again (steps 5 and 6).

## 5. Tell the app the server address

In `mobile\`:

    npx eas-cli@latest env:create preview --name EXPO_PUBLIC_API_URL --value https://some-words.trycloudflare.com --visibility plaintext

If it already exists, use `env:update` in place of `env:create`.

## 6. Build and install

    npx eas-cli@latest build --platform android --profile preview

Let EAS create the Android keystore when it asks. When the build is done, scan the QR code with the phone and install the app.
If the earlier test version (`RationalLive-test.apk`) is on the phone, uninstall it first: it is signed with a different key.

## 7. Send a push

    $key = @{ "X-Api-Key" = "<the same key as in step 4>" }
    $api = "http://localhost:5243/api/admin"

    Invoke-RestMethod "$api/customers" -Method Post -Headers $key -ContentType "application/json" -Body '{"username":"test","password":"<a password>","displayName":"Test"}'

Log in as `test` on the phone, allow notifications, and put the app in the background. Then:

    Invoke-RestMethod "$api/notifications" -Method Post -Headers $key -ContentType "application/json" -Body '{"usernames":["test"],"title":"Hello","body":"First real push"}'

`phones` in the answer must be 1. If nothing arrives, see what went wrong (use the `id` from the answer):

    Invoke-RestMethod "$api/notifications/1" -Headers $key | ConvertTo-Json

| What you see | Meaning |
|---|---|
| `phones` is 0 | The phone is not registered: notifications not allowed, or `google-services.json` missing from the build |
| `InvalidCredentials` in `errors` | The key from step 3 is missing or belongs to another Firebase project |
| `accepted` is 1 | Expo has it. The final result is collected after 15 minutes |

## iPhone

Needs a paid Apple Developer Program membership.

    npx eas-cli@latest device:create
    npx eas-cli@latest build --platform ios --profile preview

The first command registers the test iPhone. In the second, sign in with the Apple account and let EAS create the
certificates and the **push key**. No Mac is needed. Then repeat step 7.
