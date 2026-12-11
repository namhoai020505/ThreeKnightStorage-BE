namespace ThreeKnightStorage.Contracts.Customer.SupportTickets;

public record AddTicketMessageRequest(
    string Body,
    List<CreateTicketAttachmentDto>? Attachments = null
);
