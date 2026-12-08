using Bookennis.Api.Business.Billing;
using FluentAssertions;
using Newtonsoft.Json;
using Xunit;

namespace Bookennis.Api.Tests.Business.Billing;

public class BillingEmailViewModelTests
{
    /// <summary>
    /// The billing and club registration emails are sent by a Hangfire job, which stores the email as JSON with the types and reads it back.
    /// Lists made with collection expressions are types of the compiler that can't be read back; the view model keeps plain lists.
    /// </summary>
    [Fact]
    public void ViewModel_MadeWithCollectionExpressions_SurvivesTheJobSerialization()
    {
        string[] more = ["second"];
        var model = new BillingEmailViewModel("Title", "🎉", "Hi,", ["only one"], "Button", "https://example.test", ["first", .. more],
            "https://example.test/app", "Open");

        // Like the arguments of the job: the email is an object, and every value whose type differs from the declared one carries its type
        var settings = new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Auto, TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple };
        var json = JsonConvert.SerializeObject(new Envelope(model), settings);
        var back = JsonConvert.DeserializeObject<Envelope>(json, settings)!.ViewModel;

        var read = back.Should().BeOfType<BillingEmailViewModel>().Subject;
        read.Paragraphs.Should().Equal("only one");
        read.Notes.Should().Equal("first", "second");
    }

    private sealed record Envelope(object ViewModel);
}
