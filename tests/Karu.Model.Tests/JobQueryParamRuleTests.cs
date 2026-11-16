using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Jobs and parameters (add-sql-queries group 3, design D1.11, D6): a job lists YAML queries with optional\n/// parameters only; a sql query or a required parameter is KARU710.</summary>
public class JobQueryParamRuleTests
{
    [Fact]
    public void Sql_query_listed_is_refused()
    {
        var d = JobFixtures.Single("query-param-job-sql", Codes.JobReference, JobFixtures.Jobs, "Catalogue.BrandSummary");
        Assert.Equal("Catalogue.BrandSummary is a sql query; a job cannot run sql queries yet.", d.Message);
    }

    [Fact]
    public void Query_with_a_required_parameter_is_refused_naming_the_parameter()
    {
        var d = JobFixtures.Single("query-param-job-required", Codes.JobReference, JobFixtures.Jobs, "Catalogue.ProductsOfBrand");
        Assert.Equal("A job passes no parameters, so it cannot run Catalogue.ProductsOfBrand, a query with the required parameter 'brand'; an optional parameter is left out.", d.Message);
    }

    [Fact]
    public void Query_with_only_optional_parameters_loads() => Assert.Empty(JobFixtures.Load("query-param-job-optional"));
}
