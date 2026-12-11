namespace ThreeKnightStorage.Domain.Constants;

public static class StoredItemCategoryConstants
{
    public const string Furniture = "furniture";
    public const string Electronics = "electronics";
    public const string Documents = "documents";
    public const string Clothing = "clothing";
    public const string Household = "household";
    public const string Personal = "personal";
    public const string Commercial = "commercial";
    public const string Other = "other";

    public static readonly string[] All = { Furniture, Electronics, Documents, Clothing, Household, Personal, Commercial, Other };
}

public static class ItemRiskClassificationConstants
{
    public const string Standard = "standard";
    public const string Fragile = "fragile";
    public const string HighValue = "high_value";
    public const string SpecialCare = "special_care";

    public static readonly string[] All = { Standard, Fragile, HighValue, SpecialCare };
}

public static class StoredItemRulesConstants
{
    public static readonly string[] ProhibitedKeywords =
    {
        "explosive", "flammable", "weapon", "gun", "drug", "illegal", "chemical", "poison",
        "chất nổ", "chất dễ cháy", "vũ khí", "ma túy", "hàng cấm", "hóa chất độc hại", "súng"
    };
}

public static class StoredItemDeclarationSourceConstants
{
    public const string CustomerDeclared = "customer_declared";
}

public static class StoredItemVerificationStatusConstants
{
    public const string Unverified = "unverified";
    public const string Verified = "verified";

    public static readonly string[] All = { Unverified, Verified };
}

public static class StoredItemAuditConstants
{
    public const string AgreementScopePrefix = "agreement:";

    public static string BuildAgreementScopeKey(long agreementId) => $"{AgreementScopePrefix}{agreementId}";
}

public static class StoredItemMessages
{
    public const string DeclaredSuccess = "Declared stored items successfully.";
    public const string RetrievedSuccess = "Retrieved declared stored items successfully.";
    public const string UpdatedSuccess = "Stored item updated successfully.";
    public const string DeletedSuccess = "Stored item deleted successfully.";
    public const string HistoryRetrievedSuccess = "Retrieved stored item change history successfully.";
    public const string VerifiedSuccess = "Stored item verified against physical inspection successfully.";
}
