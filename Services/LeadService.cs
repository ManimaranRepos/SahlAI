using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace SahlAI.Api.Services;

public record Lead(
    string Id,
    string UserId,
    string? Name,
    string? Contact,
    string Interest,
    string Industry,
    string BusinessName,
    DateTime CreatedAtUtc);

public interface ILeadService
{
    /// <summary>
    /// Tries to extract a lead (name/phone/email) from the latest exchange and, if found
    /// and not already captured for this user, persists it locally and pushes to the CRM.
    /// Returns the captured Lead or null.
    /// </summary>
    Task<Lead?> TryCaptureAsync(string userId, string userText, IReadOnlyList<ChatTurn> history, CancellationToken ct = default);
}

public class LeadService : ILeadService
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly CrmOptions _crm;
    private readonly BotOptions _bot;
    private readonly ILogger<LeadService> _log;
    private readonly ConcurrentDictionary<string, byte> _captured = new(); // userIds already captured
    private static readonly object _fileLock = new();

    private static readonly Regex PhoneRx = new(@"(\+?\d[\d\s\-]{6,}\d)", RegexOptions.Compiled);
    private static readonly Regex EmailRx = new(@"[\w.\-]+@[\w\-]+\.[\w.\-]+", RegexOptions.Compiled);

    public LeadService(IHttpClientFactory httpFactory, IOptions<CrmOptions> crm, IOptions<BotOptions> bot, ILogger<LeadService> log)
    {
        _httpFactory = httpFactory;
        _crm = crm.Value;
        _bot = bot.Value;
        _log = log;
    }

    public async Task<Lead?> TryCaptureAsync(string userId, string userText, IReadOnlyList<ChatTurn> history, CancellationToken ct = default)
    {
        if (_captured.ContainsKey(userId)) return null;

        // Look at the current message plus recent user turns for contact details.
        var corpus = userText + "\n" + string.Join("\n", history.Where(h => h.Role == "user").Select(h => h.Content));

        var contact = EmailRx.Match(corpus).Value;
        if (string.IsNullOrEmpty(contact)) contact = PhoneRx.Match(corpus).Value.Trim();
        if (string.IsNullOrEmpty(contact)) return null; // no contact yet → not a lead

        var name = GuessName(userText) ?? GuessName(corpus);
        var interest = _bot.Industry.ToLowerInvariant() switch
        {
            "healthcare" => "Clinic appointment",
            "retail" => "Order / purchase",
            _ => "Property viewing"
        };

        var lead = new Lead(
            Id: Guid.NewGuid().ToString("N")[..10],
            UserId: userId,
            Name: name,
            Contact: contact,
            Interest: interest,
            Industry: _bot.Industry,
            BusinessName: _bot.BusinessName,
            CreatedAtUtc: DateTime.UtcNow);

        _captured.TryAdd(userId, 1);
        PersistLocally(lead);
        await PushToCrmAsync(lead, ct);
        _log.LogInformation("Lead captured {Id} for {User}: {Contact}", lead.Id, userId, contact);
        return lead;
    }

    private static string? GuessName(string text)
    {
        // "my name is X", "I am X", "this is X"
        var m = Regex.Match(text, @"(?:my name is|i am|i'm|this is|اسمي|انا)\s+([A-Za-z؀-ۿ][\w؀-ۿ]{1,20})", RegexOptions.IgnoreCase);
        return m.Success ? char.ToUpper(m.Groups[1].Value[0]) + m.Groups[1].Value[1..] : null;
    }

    private void PersistLocally(Lead lead)
    {
        try
        {
            var line = JsonSerializer.Serialize(lead) + Environment.NewLine;
            lock (_fileLock) { File.AppendAllText(_crm.LocalFile, line, Encoding.UTF8); }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not write lead to local file {File}", _crm.LocalFile);
        }
    }

    private async Task PushToCrmAsync(Lead lead, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_crm.WebhookUrl))
        {
            _log.LogInformation("CRM webhook not configured — lead saved locally only.");
            return;
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, _crm.WebhookUrl);
        if (!string.IsNullOrWhiteSpace(_crm.AuthToken))
            req.Headers.Add("Authorization", $"Bearer {_crm.AuthToken}");
        req.Content = new StringContent(JsonSerializer.Serialize(lead), Encoding.UTF8, "application/json");

        try
        {
            var client = _httpFactory.CreateClient();
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                _log.LogWarning("CRM push failed {Status}", resp.StatusCode);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "CRM push threw");
        }
    }
}
