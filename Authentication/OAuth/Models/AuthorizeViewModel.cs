namespace IT.WebServices.Authentication.OAuth.Models
{
    public class AuthorizeViewModel
    {
        public string ClientName { get; set; } = string.Empty;
        public string RedirectHost { get; set; } = string.Empty;
        public string? UserDisplayName { get; set; }
        public string? UserName { get; set; }
        public bool ShowMfa { get; set; }
        public string? Error { get; set; }
    }
}
