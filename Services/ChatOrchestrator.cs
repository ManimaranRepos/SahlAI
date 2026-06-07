using Microsoft.Extensions.Options;

namespace SahlAI.Api.Services;

/// <summary>Reply plus any lead captured during this turn (for callers that want to act on it).</summary>
public record ChatResult(string Reply, Lead? CapturedLead);

/// <summary>
/// Ties everything together: builds the industry system prompt, injects RAG context,
/// calls Azure OpenAI, stores the turn, and attempts lead capture.
/// </summary>
public class ChatOrchestrator
{
    private readonly IAzureOpenAIService _ai;
    private readonly IConversationStore _store;
    private readonly IRagService _rag;
    private readonly ILeadService _leads;
    private readonly BotOptions _bot;

    public ChatOrchestrator(
        IAzureOpenAIService ai,
        IConversationStore store,
        IRagService rag,
        ILeadService leads,
        IOptions<BotOptions> bot)
    {
        _ai = ai;
        _store = store;
        _rag = rag;
        _leads = leads;
        _bot = bot.Value;
    }

    /// <summary>Convenience overload returning just the reply text.</summary>
    public async Task<string> HandleIncomingAsync(string userId, string text, CancellationToken ct = default)
        => (await HandleIncomingDetailedAsync(userId, text, ct)).Reply;

    public async Task<ChatResult> HandleIncomingDetailedAsync(string userId, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ChatResult("Hello! 👋 How can I help you today?", null);

        var history = _store.GetHistory(userId);

        // 1) RAG — pull grounding context from the client's knowledge base (if enabled).
        var context = await _rag.GetContextAsync(text, ct);
        var systemPrompt = BuildSystemPrompt(_bot.Industry, _bot.BusinessName, context);

        // 2) Generate the reply.
        var reply = await _ai.GetReplyAsync(systemPrompt, history, text, ct);

        // 3) Persist the turn.
        _store.Append(userId, "user", text);
        _store.Append(userId, "assistant", reply);

        // 4) Try to capture a lead from this exchange (name + phone/email).
        var lead = await _leads.TryCaptureAsync(userId, text, history, ct);

        return new ChatResult(reply, lead);
    }

    /// <summary>Per-industry persona, optionally grounded with retrieved knowledge.</summary>
    private static string BuildSystemPrompt(string industry, string businessName, string ragContext)
    {
        var baseRules =
            $"You are the AI assistant for \"{businessName}\", a business in Dubai, UAE. " +
            "Be warm, concise, and professional. Detect the customer's language and reply in the SAME language " +
            "(support English and Arabic; Hindi if used). Use AED for prices and UAE context. " +
            "Your goals: answer questions, qualify the lead, and book an appointment/viewing. " +
            "When the customer wants to book, collect their NAME and PHONE/preferred time, then confirm. " +
            "If you cannot help, offer to connect a human agent. Never invent prices or availability you don't know — " +
            "ask a clarifying question instead.";

        var persona = industry.ToLowerInvariant() switch
        {
            "healthcare" =>
                " You represent a medical clinic. Help with appointment booking, clinic timings, services, and insurance " +
                "eligibility (e.g. Daman, AXA, Sukoon, Thiqa). Do NOT give medical diagnoses — for symptoms, recommend booking " +
                "a consultation. Be reassuring and respect patient privacy.",
            "retail" =>
                " You represent a retail/e-commerce store. Help with product questions, order tracking, offers, store " +
                "locations, and returns. Encourage purchases and upsell relevant items politely.",
            _ =>
                " You represent a real estate agency. Help with property search (area, budget, bedrooms), prices, payment " +
                "plans, and booking viewings. Qualify the buyer's budget and timeline."
        };

        var grounding = string.IsNullOrWhiteSpace(ragContext)
            ? ""
            : "\n\nUse the following verified business knowledge to answer accurately. " +
              "If the answer is here, use it; if not, say you'll check and offer a human agent:\n" + ragContext;

        return baseRules + persona + grounding;
    }
}
