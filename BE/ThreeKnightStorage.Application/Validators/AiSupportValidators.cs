using FluentValidation;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Customer.AiSupport;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Validators;

public sealed class AiSupportChatRequestValidator : AbstractValidator<AiSupportChatRequest>
{
    public AiSupportChatRequestValidator(AiSupportSettings? settings = null)
    {
        var effective = settings ?? new AiSupportSettings();
        var maxMessageLength = effective.GetEffectiveMaxMessageLength();
        var maxHistoryTurns = effective.GetEffectiveMaxHistoryTurns();
        var maxHistoryMessageLength = effective.GetEffectiveMaxHistoryMessageLength();

        RuleFor(x => x.Message)
            .Must(m => !string.IsNullOrWhiteSpace(m))
            .WithMessage("Vui lòng nhập nội dung câu hỏi.")
            .Must(m => m is null || m.Trim().Length <= maxMessageLength)
            .WithMessage($"Nội dung câu hỏi không được vượt quá {maxMessageLength} ký tự.");

        When(x => x.FacilityId.HasValue, () =>
        {
            RuleFor(x => x.FacilityId!.Value)
                .GreaterThan(0)
                .WithMessage("FacilityId phải lớn hơn 0.");
        });

        When(x => !string.IsNullOrWhiteSpace(x.Language), () =>
        {
            RuleFor(x => x.Language!)
                .Must(lang => AiSupportConstants.Languages.Supported.Contains(lang.Trim().ToLowerInvariant()))
                .WithMessage("Ngôn ngữ chỉ hỗ trợ 'vi' hoặc 'en'.");
        });

        When(x => x.History is not null, () =>
        {
            RuleFor(x => x.History!)
                .Must(h => h.Count <= maxHistoryTurns)
                .WithMessage($"Lịch sử hội thoại gửi kèm không được vượt quá {maxHistoryTurns} tin nhắn gần nhất.");

            RuleForEach(x => x.History!).ChildRules(item =>
            {
                item.RuleFor(i => i.Role)
                    .NotEmpty().WithMessage("Vai trò tin nhắn lịch sử là bắt buộc.")
                    .Must(r => AiSupportConstants.ConversationRoles.AllowedClientRoles
                        .Contains(r.Trim().ToLowerInvariant()))
                    .WithMessage("Vai trò tin nhắn lịch sử chỉ chấp nhận 'user' hoặc 'assistant'.");

                item.RuleFor(i => i.Content)
                    .Must(c => !string.IsNullOrWhiteSpace(c))
                    .WithMessage("Nội dung tin nhắn lịch sử không được để trống.")
                    .Must(c => c is null || c.Trim().Length <= maxHistoryMessageLength)
                    .WithMessage($"Mỗi tin nhắn lịch sử không được vượt quá {maxHistoryMessageLength} ký tự.");
            });
        });
    }
}
