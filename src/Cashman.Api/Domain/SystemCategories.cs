using System;

namespace Cashman.Api.Domain;

/// <summary>Stable category identities shared by seeding, budgets and the demo data set.</summary>
public static class SystemCategories
{
    public static readonly Guid Groceries = Guid.Parse("11111111-0000-0000-0000-000000000001");
    public static readonly Guid Dining = Guid.Parse("11111111-0000-0000-0000-000000000002");
    public static readonly Guid Transport = Guid.Parse("11111111-0000-0000-0000-000000000003");
    public static readonly Guid Subscriptions = Guid.Parse("11111111-0000-0000-0000-000000000004");
    public static readonly Guid Bills = Guid.Parse("11111111-0000-0000-0000-000000000005");
    public static readonly Guid Shopping = Guid.Parse("11111111-0000-0000-0000-000000000006");
    public static readonly Guid Fun = Guid.Parse("11111111-0000-0000-0000-000000000007");
    public static readonly Guid Housing = Guid.Parse("11111111-0000-0000-0000-000000000008");
    public static readonly Guid Other = Guid.Parse("11111111-0000-0000-0000-000000000009");
    public static readonly Guid Salary = Guid.Parse("11111111-0000-0000-0000-000000000010");
}
