using NSubstitute;
using Abp.Localization;
using Holos.Foundation.Application;
using Holos.Foundation.Domain;

namespace Holos.Foundation.EntityFrameworkCore.Tests;

public class ForCompaniesTests
{
    private sealed record Row(long Id, long CompanyId) : IMustHaveCompany;

    private static readonly Row[] Rows = [new(1, 10), new(2, 20), new(3, 30)];

    [Fact]
    public void Keeps_only_rows_of_the_given_companies() =>
        Assert.Equal([1L, 3L], Rows.AsQueryable().ForCompanies([10, 30]).Select(r => r.Id).ToArray());

    [Fact]
    public void An_empty_list_returns_no_rows() =>
        Assert.Empty(Rows.AsQueryable().ForCompanies([]));

    [Fact]
    public void Repeated_ids_do_not_duplicate_rows() =>
        Assert.Single(Rows.AsQueryable().ForCompanies([10, 10, 10]));
}

public class LocalizableDomainExceptionTests
{
    [Fact]
    public void Exposes_key_and_arguments_and_logs_as_warning()
    {
        var error = new LocalizableDomainException("Clave", 1, "dos");
        Assert.Equal("Clave", error.LocalizationKey);
        Assert.Equal("Clave", error.Message);
        Assert.Equal(new object[] { 1, "dos" }, error.LocalizationArguments);
        Assert.Equal(global::Abp.Logging.LogSeverity.Warn, error.Severity);
    }

    [Fact]
    public void Requires_a_key() =>
        Assert.Throws<ArgumentException>(() => new LocalizableDomainException(" "));

    [Fact]
    public void Translator_formats_the_arguments_with_the_configured_source()
    {
        var translator = new LocalizableExceptionTranslator(FakeLocalization("Hola {0}, tienes {1:N0}"), new LocalizableExceptionOptions { SourceName = "Fuente" });
        Assert.Equal("Hola Ana, tienes 1,500", translator.Translate(new LocalizableDomainException("Saludo", "Ana", 1500)).Replace('.', ','));
    }

    [Fact]
    public void Translator_returns_the_text_as_is_without_arguments()
    {
        var translator = new LocalizableExceptionTranslator(FakeLocalization("Texto {0}"), new LocalizableExceptionOptions { SourceName = "Fuente" });
        Assert.Equal("Texto {0}", translator.Translate(new LocalizableDomainException("K")));
    }

    private static ILocalizationManager FakeLocalization(string text)
    {
        var source = NSubstitute.Substitute.For<global::Abp.Localization.Sources.ILocalizationSource>();
        source.GetString(NSubstitute.Arg.Any<string>()).Returns(text);
        var manager = NSubstitute.Substitute.For<ILocalizationManager>();
        manager.GetSource("Fuente").Returns(source);
        return manager;
    }
}
