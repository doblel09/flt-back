using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Flt.Domain.Orders;

/// <summary>Los datos de una solicitud de reparación tal como llegan, para revisarlos (REP-01, REP-06, REP-07, SEG-05, SEG-06).</summary>
public sealed record RepairRequestInput(
    bool IsOtherBrand, string? OtherBrand, IReadOnlyCollection<RepairSymptom> Symptoms, string? Description, PropertyType? PropertyType,
    string? Address, string? City, double? Latitude, double? Longitude, string? Name, string? Phone, string? Email, PaymentMethod? PaymentMethod,
    bool AcceptedTerms, int PhotoCount, int? ApartmentCount = null);

public static class RepairRequestRules
{
    public const int MaxPhotos = 3;
    public const int MaxNameLength = 100;
    public const int MaxAddressLength = 200;
    public const int MaxCityLength = 80;
    public const int MaxReferenceLength = 200;
    public const int MaxModelLength = 80;
    public const int MaxDescriptionLength = 1000;
    public const int MaxEmailLength = 254;
    public const int MaxApartmentCount = 999;

    /// <summary>Qué versión de los términos y del uso de datos está vigente. Cambia cuando el texto cambie.</summary>
    public const string TermsVersion = "1";

    /// <summary>Sin espacios de más: «  Ana   Pérez » queda «Ana Pérez».</summary>
    public static string Clean(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Un celular dominicano: 10 cifras (809, 829 o 849), con o sin el 1 del país. Devuelve las 10 cifras, o null.</summary>
    public static string? NormalizePhone(string? phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 11 && digits[0] == '1') digits = digits[1..];
        return digits.Length == 10 && digits[..3] is "809" or "829" or "849" && digits.Length == 10 ? digits : null;
    }

    public static bool IsValidEmail(string? email)
    {
        var value = (email ?? "").Trim();
        if (value.Length is 0 or > MaxEmailLength || value.Contains(' ')) return false;
        return MailAddress.TryCreate(value, out var parsed) && parsed.Address == value && Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$");
    }

    /// <summary>REP-08: el correo es opcional. Vacío se acepta; si se escribió algo, debe estar bien escrito.</summary>
    public static bool IsValidOptionalEmail(string? email) => string.IsNullOrWhiteSpace(email) || IsValidEmail(email);

    /// <summary>Los nombres de los campos con problema, en el orden de la pantalla. Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> InvalidFields(RepairRequestInput r)
    {
        var bad = new List<string>();
        if (r.IsOtherBrand && Clean(r.OtherBrand).Length is 0 or > Settings.Brand.MaxNameLength) bad.Add("otherBrand");
        if (r.Symptoms.Count == 0) bad.Add("symptoms");
        if (r.Symptoms.Contains(RepairSymptom.Other) && Clean(r.Description).Length == 0) bad.Add("description");
        if (Clean(r.Description).Length > MaxDescriptionLength) bad.Add("description");
        if (r.PropertyType is null) bad.Add("propertyType");
        // CAP-05: la cantidad es opcional, de 1 a 999 y solo de un edificio.
        if (r.ApartmentCount is not null && (r.PropertyType != PropertyType.Building || r.ApartmentCount is < 1 or > MaxApartmentCount)) bad.Add("apartmentCount");
        if (Clean(r.Address).Length is 0 or > MaxAddressLength) bad.Add("address");
        if (Clean(r.City).Length is 0 or > MaxCityLength) bad.Add("city");
        if (r.Latitude is not (>= -90 and <= 90) || r.Longitude is not (>= -180 and <= 180)) bad.Add("location");
        if (Clean(r.Name).Length is 0 or > MaxNameLength) bad.Add("name");
        if (NormalizePhone(r.Phone) is null) bad.Add("phone");
        if (!IsValidOptionalEmail(r.Email)) bad.Add("email");
        if (r.PaymentMethod is null) bad.Add("paymentMethod");
        if (r.PhotoCount > MaxPhotos) bad.Add("photos");
        if (!r.AcceptedTerms) bad.Add("acceptedTerms");
        return bad.Distinct().ToList();
    }

    /// <summary>1 se muestra «0001».</summary>
    public static string FormatNumber(int number) => number.ToString("0000");
}
