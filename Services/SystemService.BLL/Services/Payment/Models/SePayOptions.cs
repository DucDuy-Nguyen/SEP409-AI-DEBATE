namespace SystemService.BLL.Services.Payment.Models
{
    public class SePayOptions
    {
        public bool Enabled { get; set; } = false;
        public string BankCode { get; set; } = string.Empty;
        public string AccountNumber { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public string WebhookSecret { get; set; } = string.Empty;
        public string PaymentCodePrefix { get; set; } = "ADPP";
        public int PaymentExpirationMinutes { get; set; } = 15;
    }
}
