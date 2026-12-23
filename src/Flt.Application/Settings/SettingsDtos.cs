using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Settings;

/// <summary>Tarifas y punto de partida. Solo el panel lo ve: el punto de partida nunca sale por una ruta pública (TAR-07).</summary>
public sealed record RatesDto(
    decimal BaseFee, decimal PerKmFee, int CoverageKm, int BufferMinutes, double? StartLatitude, double? StartLongitude, bool HasStartPoint);

public sealed record UpdateRatesRequest(
    [Required] decimal? BaseFee, [Required] decimal? PerKmFee, [Required] int? CoverageKm, [Required] int? BufferMinutes,
    double? StartLatitude, double? StartLongitude);

public sealed record BrandDto(Guid Id, string Name, bool IsActive);

/// <summary>Lo que ve el cliente: solo el nombre de las marcas activas.</summary>
public sealed record PublicBrandDto(Guid Id, string Name);

public sealed record CreateBrandRequest(string? Name);

public sealed record UpdateBrandRequest(string? Name, [Required] bool? IsActive);

public sealed record BusinessProfileDto(string Name, string? Email, string? Phone, string? WhatsApp, string? InvoiceAddress);

/// <summary>Lo que ve el sitio público: sin dirección ni punto de partida. Lo que el administrador no escribió va vacío.</summary>
public sealed record PublicBusinessDto(string Name, string Phone, string WhatsApp, string Email, string City);

public sealed record UpdateBusinessProfileRequest(string? Name, string? Email, string? Phone, string? WhatsApp, string? InvoiceAddress);

public sealed record BankAccountDto(Guid Id, string Bank, string Number, string Holder, bool IsActive);

public sealed record CreateBankAccountRequest(string? Bank, string? Number, string? Holder);

public sealed record UpdateBankAccountRequest(string? Bank, string? Number, string? Holder, [Required] bool? IsActive);
