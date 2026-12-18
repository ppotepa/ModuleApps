using Microsoft.Extensions.Configuration;
using Runtime;

namespace Modules.Hosting;

public sealed class MessagingOptions
{
    internal int MaxDepth { get; private set; } = 16;
    private MessageLimits limits = new();

    public MessagingOptions WithMaxDepth(int depth) { MaxDepth = depth; return this; }
    public MessagingOptions WithMaxConcurrency(int count) { limits = limits with { MaximumConcurrency = count }; return this; }
    public MessagingOptions WithQueueCapacity(int count) { limits = limits with { MaximumQueued = count }; return this; }
    public MessagingOptions WithMaxBytes(int count) { limits = limits with { MaximumBytes = count }; return this; }

    internal MessageLimits Read(IConfiguration config)
    {
        var result = new MessageLimits(config.GetValue("Messaging:MaxBytes", limits.MaximumBytes),
            config.GetValue("Messaging:MaxConcurrency", limits.MaximumConcurrency),
            config.GetValue("Messaging:QueueCapacity", limits.MaximumQueued));
        result.Validate();
        return result;
    }
}
