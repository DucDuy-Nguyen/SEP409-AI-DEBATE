using System.Threading;
using System.Threading.Tasks;

namespace SystemService.BLL.Services.Identity.Interfaces
{
    public interface IEmailService
    {
        Task SendOtpEmailAsync(string toEmail, string otpCode, string purpose, CancellationToken cancellationToken = default);

        /// <summary>
        /// Tells someone they judge a competition. setupLink: a link to set the password of the account created for them
        /// (null when they already have an account and simply sign in).
        /// </summary>
        Task SendJudgeInvitationAsync(string toEmail, string fullName, string competitionTitle, string? setupLink,
            CancellationToken cancellationToken = default);
    }
}
