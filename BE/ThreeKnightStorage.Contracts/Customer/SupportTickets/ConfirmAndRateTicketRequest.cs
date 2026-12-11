namespace ThreeKnightStorage.Contracts.Customer.SupportTickets;

public record ConfirmAndRateTicketRequest(
    short Score,
    string? Comment = null
);
