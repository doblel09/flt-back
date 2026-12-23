namespace Flt.Application.Files;

/// <summary>Lo que recibe quien sube una foto. El cliente usa <c>Id</c> para asociarla a su orden y para pedirla de nuevo.</summary>
public sealed record UploadedFileDto(Guid Id, string FileName, string ContentType, long Size, string Purpose);
