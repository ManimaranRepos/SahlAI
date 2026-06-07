using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SahlAI.Api.Services;

namespace SahlAI.Api;

public static class WhatsAppWebhook
{
    public static void MapWhatsAppWebhook(this WebApplication app)
    {
        // ---- 1) GET /webhook  → Meta verification handshake ----
        // Meta calls this once when you register the webhook. Echo hub.challenge
        // back if the verify token matches what you configured.
        app.MapGet("/webhook", (HttpRequest request, IOptions<WhatsAppOptions> waOpt) =>
        {
            var mode = request.Query["hub.mode"];
            var token = request.Query["hub.verify_token"];
            var challenge = request.Query["hub.challenge"];

            if (mode == "subscribe" && token == waOpt.Value.VerifyToken)
                return Results.Text(challenge!); // must return the raw challenge

            return Results.StatusCode(StatusCodes.Status403Forbidden);
        });

        // ---- 2) POST /webhook  → incoming messages from customers ----
        app.MapPost("/webhook", async (
            HttpRequest request,
            ChatOrchestrator orchestrator,
            IWhatsAppService whatsapp,
            IOptions<WhatsAppOptions> waOpt,
            ILoggerFactory loggerFactory) =>
        {
            var log = loggerFactory.CreateLogger("WhatsAppWebhook");

            using var reader = new StreamReader(request.Body);
            var raw = await reader.ReadToEndAsync();

            // ---- Security: verify Meta's X-Hub-Signature-256 (HMAC-SHA256 over the raw body) ----
            // Skipped automatically when AppSecret is not configured (local dev).
            if (!VerifySignature(raw, request.Headers["X-Hub-Signature-256"], waOpt.Value.AppSecret, log))
                return Results.StatusCode(StatusCodes.Status401Unauthorized);

            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                // Navigate: entry[].changes[].value.messages[]
                if (!root.TryGetProperty("entry", out var entries)) return Results.Ok();

                foreach (var entry in entries.EnumerateArray())
                {
                    if (!entry.TryGetProperty("changes", out var changes)) continue;

                    foreach (var change in changes.EnumerateArray())
                    {
                        if (!change.TryGetProperty("value", out var value)) continue;
                        if (!value.TryGetProperty("messages", out var messages)) continue; // status callbacks have no "messages"

                        foreach (var msg in messages.EnumerateArray())
                        {
                            var from = msg.GetProperty("from").GetString() ?? "";
                            var type = msg.TryGetProperty("type", out var t) ? t.GetString() : "text";

                            // We handle text messages in the MVP. (Extend for buttons/media later.)
                            if (type != "text") continue;

                            var text = msg.GetProperty("text").GetProperty("body").GetString() ?? "";
                            log.LogInformation("Incoming from {From}: {Text}", from, text);

                            var result = await orchestrator.HandleIncomingDetailedAsync(from, text);
                            await whatsapp.SendTextAsync(from, result.Reply);

                            if (result.CapturedLead is not null)
                                log.LogInformation("Lead captured via WhatsApp: {Id} ({Contact})",
                                    result.CapturedLead.Id, result.CapturedLead.Contact);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Failed to process webhook payload");
            }

            // Always return 200 quickly so Meta doesn't retry/disable the webhook.
            return Results.Ok();
        });
    }

    /// <summary>
    /// Validates Meta's signature header: value is "sha256=" + hex(HMAC_SHA256(appSecret, rawBody)).
    /// Returns true (allow) when no AppSecret is configured, so local development still works.
    /// </summary>
    private static bool VerifySignature(string rawBody, string? header, string appSecret, ILogger log)
    {
        if (string.IsNullOrWhiteSpace(appSecret))
            return true; // dev mode — verification disabled

        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
        {
            log.LogWarning("Webhook rejected: missing/invalid X-Hub-Signature-256 header");
            return false;
        }

        var provided = header["sha256=".Length..];
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(appSecret));
        var computed = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();

        var ok = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(computed),
            Encoding.UTF8.GetBytes(provided.ToLowerInvariant()));

        if (!ok) log.LogWarning("Webhook rejected: signature mismatch");
        return ok;
    }
}
