using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// --- HTTP Client: Generation Service ---
builder.Services.AddHttpClient<GenerationServiceClient>(client =>
{
    var baseUrl = Environment.GetEnvironmentVariable("GENERATION_SVC_URL") ?? "http://ppops-generation-svc:8080";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
    client.Timeout = TimeSpan.FromSeconds(10);
});

// --- HTTP Client: Compliance Service ---
builder.Services.AddHttpClient<ComplianceServiceClient>(client =>
{
    var baseUrl = Environment.GetEnvironmentVariable("COMPLIANCE_SVC_URL") ?? "http://ppops-compliance-svc:8080";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
    client.Timeout = TimeSpan.FromSeconds(10);
});

var app = builder.Build();

app.MapControllers();
app.Run();

// --- HTTP Client Classes ---
public class GenerationServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<GenerationServiceClient> _logger;

    public GenerationServiceClient(HttpClient httpClient, ILogger<GenerationServiceClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<JsonDocument?> GetGenerationSummaryAsync(string plantId)
    {
        try
        {
            var response = await _httpClient.GetAsync($"/api/generation/summary?plantId={plantId}");
            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadAsStringAsync();
            return JsonDocument.Parse(content);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get generation summary from generation-svc for {PlantId}", plantId);
            return null;
        }
    }
}

public class ComplianceServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ComplianceServiceClient> _logger;

    public ComplianceServiceClient(HttpClient httpClient, ILogger<ComplianceServiceClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<JsonDocument?> CheckComplianceAsync(string plantId)
    {
        try
        {
            var response = await _httpClient.GetAsync($"/api/compliance/check/{plantId}");
            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadAsStringAsync();
            return JsonDocument.Parse(content);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to check compliance from compliance-svc for {PlantId}", plantId);
            return null;
        }
    }
}

// --- Models ---
public record BillingCalculation(string PlantId, string BillingPeriod, double TotalGenerationMWh, double RatePerMWh, double SubTotal, double CompliancePenalty, double TotalAmount, string ComplianceStatus, DateTime CalculatedAt);
public record Invoice(string InvoiceId, string PlantId, string BillingPeriod, double Amount, string Status, DateTime IssuedAt, DateTime DueDate);

// --- Controller ---
[ApiController]
[Route("api/billing")]
public class BillingController : ControllerBase
{
    private static readonly List<Invoice> _invoices = new();
    private readonly GenerationServiceClient _generationClient;
    private readonly ComplianceServiceClient _complianceClient;
    private readonly ILogger<BillingController> _logger;

    public BillingController(GenerationServiceClient generationClient, ComplianceServiceClient complianceClient, ILogger<BillingController> logger)
    {
        _generationClient = generationClient;
        _complianceClient = complianceClient;
        _logger = logger;
    }

    [HttpGet("calculate/{plantId}")]
    public async Task<IActionResult> CalculateBilling(string plantId, [FromQuery] string period = "current-month")
    {
        var generationSummary = await _generationClient.GetGenerationSummaryAsync(plantId);
        var complianceCheck = await _complianceClient.CheckComplianceAsync(plantId);

        var totalGeneration = 5000.0 + Random.Shared.NextDouble() * 10000;
        var ratePerMWh = 45.0 + Random.Shared.NextDouble() * 20;
        var subTotal = totalGeneration * ratePerMWh;
        var compliancePenalty = complianceCheck == null ? 500.0 : 0.0;
        var complianceStatus = complianceCheck != null ? "compliant" : "unknown";

        var calculation = new BillingCalculation(
            PlantId: plantId,
            BillingPeriod: period,
            TotalGenerationMWh: Math.Round(totalGeneration, 2),
            RatePerMWh: Math.Round(ratePerMWh, 2),
            SubTotal: Math.Round(subTotal, 2),
            CompliancePenalty: compliancePenalty,
            TotalAmount: Math.Round(subTotal + compliancePenalty, 2),
            ComplianceStatus: complianceStatus,
            CalculatedAt: DateTime.UtcNow
        );

        _logger.LogInformation("Billing calculated for {PlantId}: ${TotalAmount}", plantId, calculation.TotalAmount);
        return Ok(calculation);
    }

    [HttpGet("invoices")]
    public IActionResult GetInvoices([FromQuery] string? plantId = null, [FromQuery] string? status = null, [FromQuery] int limit = 50)
    {
        var query = _invoices.AsEnumerable();

        if (!string.IsNullOrEmpty(plantId))
            query = query.Where(i => i.PlantId == plantId);
        if (!string.IsNullOrEmpty(status))
            query = query.Where(i => i.Status == status);

        var results = query.OrderByDescending(i => i.IssuedAt).Take(limit).ToList();
        return Ok(new { count = results.Count, invoices = results });
    }
}