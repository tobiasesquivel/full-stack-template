using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Dune.Analyzers.Tests;

public sealed class OffsetPaginationBanTests
{
    [Fact]
    public async Task SkipOnAQueryIsBannedInTheRealList()
    {
        var diagnostics = await BannedApiHost.AnalyzeAsync(
            BannedApiHost.RealBannedSymbols(),
            new List<(string, string)>
            {
                ("backend/Features/Invoices/ListInvoices/ListInvoicesQueryHandler.cs", """
                    using System.Linq;
                    namespace TemplateApp.Features.Invoices.ListInvoices;
                    public sealed class Handler
                    {
                        public IQueryable<int> Page(IQueryable<int> invoices, int page, int pageSize) =>
                            invoices.OrderBy(id => id).Skip(page * pageSize).Take(pageSize);

                        public IQueryable<int> Written(IQueryable<int> invoices) =>
                            Queryable.Skip(invoices, 20);
                    }
                    """),
            });

        var lines = diagnostics
            .Where(diagnostic => diagnostic.Id == "RS0030")
            .Select(diagnostic => diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1)
            .Distinct()
            .OrderBy(line => line)
            .ToArray();
        Assert.Equal(new[] { 6, 9 }, lines);
    }

    [Fact]
    public async Task SkipOnALoadedListAndAKeysetPageStayAllowed()
    {
        var diagnostics = await BannedApiHost.AnalyzeAsync(
            BannedApiHost.RealBannedSymbols(),
            new List<(string, string)>
            {
                ("backend/Features/Invoices/ListInvoices/ListInvoicesQueryHandler.cs", """
                    using System.Collections.Generic;
                    using System.Linq;
                    namespace TemplateApp.Features.Invoices.ListInvoices;
                    public sealed class Handler
                    {
                        public IQueryable<int> Page(IQueryable<int> invoices, int after, int pageSize) =>
                            invoices.Where(id => id < after).OrderByDescending(id => id).Take(pageSize + 1);

                        public IEnumerable<int> Rest(List<int> loaded) => loaded.Skip(1);
                    }
                    """),
            });

        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "RS0030");
    }

}
