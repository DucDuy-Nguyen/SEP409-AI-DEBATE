using Xunit;

namespace SystemService.Tests.Organizer
{
    public class DevAccountSeedTests
    {
        /// <summary>The seeded admin2@test.com logs in with Test@12345 through AuthService (BCrypt.Net-Next).</summary>
        [Fact]
        public void Admin2Hash_VerifiesWithTheLoginLibrary()
        {
            const string hash = "$2a$11$Cxp5EAoO0yq/h/AicFxs1OTTWvldzKEEGE2Y.d.Cpdnlz6ROFbosK";
            Assert.True(BCrypt.Net.BCrypt.Verify("Test@12345", hash));
            Assert.False(BCrypt.Net.BCrypt.Verify("Test@1234", hash));
        }
    }
}
