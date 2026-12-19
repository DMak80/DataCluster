namespace DataCluster.AdminPanel.Api.Auth;

/// <summary>Ответ GET /api/auth/me: только факт сессии.</summary>
public sealed record MeDto(bool Authenticated);
