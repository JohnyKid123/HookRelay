namespace HookRelay.Core.Enums;

public enum DeliveryStatus
{
    Pending = 0,
    InFlight = 1,
    Retrying = 2,
    Delivered = 3,
    DeadLettered = 4
}
