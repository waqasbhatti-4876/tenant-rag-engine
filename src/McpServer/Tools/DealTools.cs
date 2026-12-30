using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using TenantRag.Application.Agents;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Documents;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.McpServer.Tools;

[McpServerToolType]
public sealed class DealTools(AppDbContext db, RunIdentity identity)
{
    // No parameters: the token says which deal.
    [McpServerTool(Name = ToolNames.GetDeal, ReadOnly = true, OpenWorld = false)]
    [Authorize(Policy = ToolNames.GetDeal)]
    [Description(
        "The figures of the loan application you are checking, as the applicant stated them, "
            + "and the list of its documents. Only a document with status Ready can be searched."
    )]
    public async Task<DealOverview> GetDealAsync(CancellationToken ct)
    {
        var deal = await db.Deals.AsNoTracking().SingleAsync(d => d.Id == identity.DealId, ct);
        var documents = await (
            from link in db.DealDocuments
            join document in db.Documents on link.DocumentId equals document.Id
            where link.DealId == identity.DealId
            orderby document.FileName, document.Id
            select new DealDocumentOverview(
                document.FileName,
                link.Kind,
                document.Status,
                document.PageCount
            )
        ).ToListAsync(ct);

        return new DealOverview(
            deal.Reference,
            deal.Name,
            deal.BorrowerName,
            deal.PropertyType,
            deal.City,
            deal.FloorAreaM2,
            deal.PurchasePrice,
            deal.LoanAmount,
            deal.StatedNoi,
            deal.Currency,
            deal.AnnualRate,
            deal.AmortizationYears,
            documents
        );
    }
}

/// <summary>What a model gets to see. No IDs: it has no use for them.</summary>
/// <param name="StatedNoi">Net operating income of one year.</param>
/// <param name="AnnualRate">0.065 = 6.5%.</param>
public sealed record DealOverview(
    string Reference,
    string Name,
    string BorrowerName,
    PropertyType PropertyType,
    string City,
    decimal FloorAreaM2,
    decimal PurchasePrice,
    decimal LoanAmount,
    decimal StatedNoi,
    string Currency,
    decimal AnnualRate,
    int AmortizationYears,
    IReadOnlyList<DealDocumentOverview> Documents
);

public sealed record DealDocumentOverview(
    string FileName,
    DealDocumentKind Kind,
    DocumentStatus Status,
    int? Pages
);
