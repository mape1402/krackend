using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Supplies the explicit HTTP feedback dependency to direct PageModel unit fixtures.</summary>
internal static class PageModelFeedbackTestExtensions
{
    internal static T WithTempData<T>(this T page) where T : PageModel
    {
        var provider = Substitute.For<ITempDataProvider>();
        provider.LoadTempData(Arg.Any<HttpContext>()).Returns(new Dictionary<string, object>());
        page.TempData = new TempDataDictionary(new DefaultHttpContext(), provider);
        return page;
    }
}
