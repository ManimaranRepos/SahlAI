#!/usr/bin/env bash
# One-time Azure provisioning for Sahl AI (UAE North region).
# Requires: Azure CLI (`az login` first). Adjust names/region as needed.
set -euo pipefail

RG="sahlai-rg"
LOCATION="uaenorth"
PLAN="sahlai-plan"
APP="sahlai-api"          # must be globally unique → change if taken

echo "Creating resource group..."
az group create -n "$RG" -l "$LOCATION"

echo "Creating Linux App Service plan (B1)..."
az appservice plan create -g "$RG" -n "$PLAN" --sku B1 --is-linux

echo "Creating Web App (.NET 8)..."
az webapp create -g "$RG" -p "$PLAN" -n "$APP" --runtime "DOTNETCORE:8.0"

echo "Setting application settings (replace placeholder values!)..."
az webapp config appsettings set -g "$RG" -n "$APP" --settings \
  AzureOpenAI__Endpoint="https://YOUR-RESOURCE.openai.azure.com" \
  AzureOpenAI__ApiKey="REPLACE_ME" \
  AzureOpenAI__Deployment="gpt-4o" \
  WhatsApp__AccessToken="REPLACE_ME" \
  WhatsApp__PhoneNumberId="REPLACE_ME" \
  WhatsApp__VerifyToken="sahl-verify-token" \
  WhatsApp__AppSecret="REPLACE_ME" \
  Bot__Industry="healthcare" \
  Bot__BusinessName="Al Noor Medical Clinic" \
  Rag__Enabled="false" \
  Crm__WebhookUrl=""

echo "Done. Webhook URL: https://$APP.azurewebsites.net/webhook"
echo "Next: add AZURE_WEBAPP_PUBLISH_PROFILE secret in GitHub and push to main to deploy."
