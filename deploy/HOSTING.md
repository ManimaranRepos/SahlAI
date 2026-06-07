# Hosting Sahl AI on Azure — 24/7 Deployment Walkthrough

Goes from "runs on my laptop with ngrok" → "always-on in the cloud, UAE region."
Tailored to your setup: resource group `sahlai-rg`, region `uaenorth`, Azure OpenAI `sahlai-openai-mani` (deployment `gpt-4o`).

Run everything in **Git Bash**. Replace the few CAPITALISED placeholders.

---

## 0. Prerequisites (one-time)

**Install the Azure CLI** if you don't have it:
- Download: https://aka.ms/installazurecliwindows  → run the MSI.
- Reopen Git Bash, then check:
  ```bash
  az version
  ```

**Log in** (opens a browser — pick the same account that has your Azure subscription):
```bash
az login
```
Set the right subscription (you already have one):
```bash
az account set --subscription "5723ec67-2fed-48a8-9fc5-b656e934e82f"
```

---

## 1. Create the App Service (the always-on host)

Your resource group already exists (`sahlai-rg`). Create a Linux plan + web app.
The web app name must be **globally unique** — change `sahlai-api-mani` if it's taken.

```bash
# App Service plan — B1 tier supports "Always On" (needed so the bot never sleeps)
az appservice plan create -g sahlai-rg -n sahlai-plan --sku B1 --is-linux -l uaenorth

# The web app, running .NET 8
az webapp create -g sahlai-rg -p sahlai-plan -n sahlai-api-mani --runtime "DOTNETCORE:8.0"

# Keep it warm 24/7 (no cold-start, webhook always reachable)
az webapp config set -g sahlai-rg -n sahlai-api-mani --always-on true
```

Your public URL is now: **`https://sahlai-api-mani.azurewebsites.net`**
Your webhook URL will be: **`https://sahlai-api-mani.azurewebsites.net/webhook`**

---

## 2. Put your secrets into Azure (not in the repo)

In the cloud, config comes from **App Settings**, not user-secrets. Set them all in one call.
Use `__` (double underscore) — that's how Azure maps to .NET's `:` config keys.

```bash
az webapp config appsettings set -g sahlai-rg -n sahlai-api-mani --settings \
  AzureOpenAI__Endpoint="https://sahlai-openai-mani.openai.azure.com" \
  AzureOpenAI__ApiKey="YOUR_AZURE_OPENAI_KEY" \
  AzureOpenAI__Deployment="gpt-4o" \
  WhatsApp__PhoneNumberId="1086206094583930" \
  WhatsApp__AccessToken="YOUR_PERMANENT_WHATSAPP_TOKEN" \
  WhatsApp__VerifyToken="sahl-verify-token" \
  WhatsApp__AppSecret="YOUR_APP_SECRET" \
  Bot__Industry="realestate" \
  Bot__BusinessName="Dubai Homes Realty"
```

Notes:
- `YOUR_AZURE_OPENAI_KEY` — from Azure portal → `sahlai-openai-mani` → Keys and Endpoint. (Rotate it first since it was exposed earlier.)
- `YOUR_PERMANENT_WHATSAPP_TOKEN` — use a **System User token** (Section 6), not the 24h test token.
- `WhatsApp__AppSecret` — Meta app → Settings → Basic → App secret. Enables webhook signature verification in production.

---

## 3. Deploy the code

**Option A — Manual (simplest for the first deploy):**
```bash
cd /c/Users/manimaran/Projects/SahlAI-MVP
dotnet publish -c Release -o ./publish
cd publish
# zip the published output
powershell "Compress-Archive -Path * -DestinationPath ../app.zip -Force"
cd ..
# push the zip to Azure
az webapp deploy -g sahlai-rg -n sahlai-api-mani --src-path app.zip --type zip
```

**Option B — Automatic on every git push (recommended long-term):**
Your repo already has `.github/workflows/deploy.yml`. To enable it:
1. Azure portal → `sahlai-api-mani` → Overview → **Get publish profile** (downloads an XML file).
2. GitHub → repo → Settings → Secrets and variables → Actions → **New secret**:
   - Name: `AZURE_WEBAPP_PUBLISH_PROFILE`
   - Value: paste the entire XML.
3. In `.github/workflows/deploy.yml`, make sure `AZURE_WEBAPP_NAME: sahlai-api-mani` matches.
4. `git push origin main` → it builds and deploys automatically.

---

## 4. Verify it's live

```bash
curl https://sahlai-api-mani.azurewebsites.net/
# -> {"service":"Sahl AI","status":"running",...}
```
Test the brain end-to-end:
```bash
curl -X POST https://sahlai-api-mani.azurewebsites.net/api/chat/test \
  -H "Content-Type: application/json" \
  -d '{"from":"+971500000000","text":"2BR in Dubai Marina with payment plans"}'
```
A gpt-4o reply = your cloud host is working.

---

## 5. Point WhatsApp at the cloud (retire ngrok)

In Meta → WhatsApp → Configuration → Webhook → **Edit**:
- Callback URL: `https://sahlai-api-mani.azurewebsites.net/webhook`
- Verify token: `sahl-verify-token`
- **Verify and save** → subscribe to `messages` (already done).

Now message your WhatsApp number — it replies from the cloud, with your laptop **off**. ngrok and `dotnet run` are no longer needed. ✅

---

## 6. Production hardening (do before real clients)

1. **Permanent token (no more 24h expiry):**
   - Meta **Business Settings** → **System Users** → Add → name it "SahlAI-Server", role Admin.
   - **Add Assets** → assign your WhatsApp app + WhatsApp account.
   - **Generate New Token** → select the app → check `whatsapp_business_messaging` and `whatsapp_business_management` → generate. This token does **not** expire.
   - Update Azure: `az webapp config appsettings set -g sahlai-rg -n sahlai-api-mani --settings WhatsApp__AccessToken="NEW_SYSTEM_TOKEN"`
2. **Your own business number** — Meta → WhatsApp → "Production setup": add + verify your real number, complete **business verification**.
3. **Rotate the exposed Azure key** (Keys and Endpoint → Regenerate) and update the app setting.
4. **Scale** — B1 is fine to start; move to S1/P1v3 as traffic grows. Add Application Insights for monitoring.
5. **Custom domain** (optional) — e.g. `api.sahl.ai` via App Service → Custom domains.

---

## Troubleshooting

| Symptom | Fix |
|---|---|
| Webhook "verify" fails | App not deployed/awake, or VerifyToken mismatch. Hit the `/` URL to confirm it's up. |
| Bot receives but doesn't reply (403/131005) | `WhatsApp__AccessToken` wrong/expired → set the System User token. |
| "WhatsApp not configured" in logs | `AccessToken` or `PhoneNumberId` app setting is empty. |
| 500 on chat | Check `AzureOpenAI__*` settings; view logs: `az webapp log tail -g sahlai-rg -n sahlai-api-mani` |
| Data residency for healthcare | Switch the gpt-4o deployment from Global Standard to a regional Standard deployment. |

**Live log streaming** (super useful):
```bash
az webapp log tail -g sahlai-rg -n sahlai-api-mani
```
