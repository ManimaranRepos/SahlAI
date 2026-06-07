# Connecting WhatsApp (Cloud API) to Sahl AI

End goal: a real WhatsApp number that, when messaged, replies via your gpt-4o bot.

## Part A — Expose your local server with ngrok

Meta needs a public HTTPS URL to reach your `localhost:5000`. ngrok provides one.

1. Download ngrok: https://ngrok.com/download (or `choco install ngrok`). Create a free account.
2. Copy your authtoken from the ngrok dashboard, then run once:
   ```bash
   ngrok config add-authtoken YOUR_AUTHTOKEN
   ```
3. With `dotnet run` still running in another window, start the tunnel:
   ```bash
   ngrok http 5000
   ```
4. Copy the HTTPS forwarding URL it shows, e.g. `https://ab12-34-56.ngrok-free.app`.
   Your webhook URL will be that + `/webhook`.

Keep this window open — closing ngrok changes the URL.

## Part B — Create the Meta WhatsApp app

1. Go to https://developers.facebook.com → log in → **My Apps** → **Create App**.
2. Use case: choose **Other** → type **Business** → name it (e.g. "Sahl AI") → create.
3. On the app dashboard, find **WhatsApp** → **Set up**.
4. Open **WhatsApp → API Setup**. Here you'll see:
   - A **test phone number** (Meta provides one free).
   - **Phone number ID** — copy it.
   - A **temporary access token** (24h) — copy it. (Later: create a permanent token via a System User.)
   - **Add recipient**: register YOUR personal WhatsApp number so you can test.

## Part C — Configure the webhook in Meta

1. In **WhatsApp → Configuration → Webhook**, click **Edit**:
   - **Callback URL**: `https://YOUR-NGROK.ngrok-free.app/webhook`
   - **Verify token**: `sahl-verify-token`  (matches appsettings)
   - Click **Verify and save** → your app's `GET /webhook` answers the handshake.
2. Under **Webhook fields**, subscribe to **messages**.

## Part D — Put the credentials into your app (securely)

Use user-secrets (never commit tokens):
```bash
cd C:/Users/manimaran/Projects/SahlAI-MVP
dotnet user-secrets set "WhatsApp:AccessToken" "YOUR_TEMP_TOKEN"
dotnet user-secrets set "WhatsApp:PhoneNumberId" "YOUR_PHONE_NUMBER_ID"
```
Then restart the server (Ctrl+C, `dotnet run`).

> Optional security: also set the App Secret to verify incoming payloads:
> `dotnet user-secrets set "WhatsApp:AppSecret" "YOUR_APP_SECRET"` (found in App → Settings → Basic).

## Part E — Test

From your registered phone, send a WhatsApp message to the Meta **test number**.
You should get an AI reply back within a couple of seconds. 🎉

## Notes & gotchas
- Temp token expires in 24h — fine for testing; create a permanent token before going live.
- In test mode you can only message numbers you've added as recipients.
- If the webhook "Verify and save" fails: confirm `dotnet run` AND `ngrok` are both running, and the verify token matches exactly.
- Free ngrok URLs change each restart — update the Meta callback URL if you restart ngrok.
