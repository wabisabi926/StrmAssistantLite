using StrmAssistant.Common;
using StrmAssistant.Core;
using Xunit;

namespace StrmAssistant.Tests
{
    public class ApiAvailabilityPolicyTests
    {
        [Fact]
        public void Emby411_MissingComponentsAreKnownUnsupported()
        {
            Assert.True(ApiAvailabilityPolicy.MissingComponentsAreUnsupported(EmbyApiVersion.V4_11));
        }
    }
}
