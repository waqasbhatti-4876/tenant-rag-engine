namespace TenantRag.Domain.Chunks;

/// <summary>A highlighted region on a PDF page, in PDF points with a top-left origin.</summary>
public sealed record BoundingBox(int Page, double X, double Y, double Width, double Height);
