using SahlAI.Api;
using SahlAI.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ----- Configuration sections -----
builder.Services.Configure<AzureOpenAIOptions>(builder.Configuration.GetSection("AzureOpenAI"));
builder.Services.Configure<WhatsAppOptions>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.Configure<BotOptions>(builder.Configuration.GetSection("Bot"));
builder.Services.Configure<RagOptions>(builder.Configuration.GetSection("Rag"));
builder.Services.Configure<CrmOptions>(builder.Configuration.GetSection("Crm"));

// ----- Services -----
builder.Services.AddHttpClient();                                  // IHttpClientFactory
builder.Services.AddSingleton<IConversationStore, InMemoryConversationStore>();
builder.Services.AddSingleton<IAzureOpenAIService, AzureOpenAIService>();
builder.Services.AddSingleton<IWhatsAppService, WhatsAppService>();
builder.Services.AddSingleton<ILeadService, LeadService>();
builder.Services.AddSingleton<ChatOrchestrator>();

// RAG: use Azure AI Search when enabled, otherwise a no-op implementation.
var ragEnabled = builder.Configuration.GetValue<bool>("Rag:Enabled");
if (ragEnabled)
    builder.Services.AddSingleton<IRagService, AzureSearchRagService>();
else
    builder.Services.AddSingleton<IRagService, NullRagService>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS — lets the website (any origin) call the chat API from a browser.
// For production, replace AllowAnyOrigin() with .WithOrigins("https://your-site.com").
builder.Services.AddCors(options =>
{
    options.AddPolicy("web", p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

app.UseCors("web");

app.UseSwagger();
app.UseSwaggerUI();

// Health check
app.MapGet("/", () => Results.Ok(new { service = "Sahl AI", status = "running", time = DateTime.UtcNow }));

// Register the WhatsApp webhook endpoints (GET verify + POST receive)
app.MapWhatsAppWebhook();

// Simple test endpoint so you can try the AI without WhatsApp configured.
// POST /api/chat/test  { "from": "test-user", "text": "Book a viewing in Marina" }
app.MapPost("/api/chat/test", async (TestChatRequest req, ChatOrchestrator orchestrator) =>
{
    var result = await orchestrator.HandleIncomingDetailedAsync(req.From ?? "test-user", req.Text ?? "");
    return Results.Ok(new { reply = result.Reply, lead = result.CapturedLead });
});

app.Run();

public record TestChatRequest(string? From, string? Text);
