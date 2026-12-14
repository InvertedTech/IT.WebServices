namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    public record LinkedRolesResult(
        LinkedRolesStatus Status,
        string? Error = null
        )
    {
        public bool IsOk => Status == LinkedRolesStatus.Ok;
    }

    public record LinkedRolesResult<T>(
        LinkedRolesStatus Status,
        T? Value = default,
        string? Error = null) : LinkedRolesResult(Status, Error);
}
