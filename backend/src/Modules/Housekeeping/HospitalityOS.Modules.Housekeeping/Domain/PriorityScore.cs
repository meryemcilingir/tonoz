namespace HospitalityOS.Modules.Housekeeping.Domain;

/// <summary>What a task's priority is computed from (H5, task 5.8): everything known when the list is read.</summary>
/// <param name="Type">The task's type (its base score).</param>
/// <param name="Vip">The stay is a VIP's (events carry a flag, not the level).</param>
/// <param name="ArrivalToday">A guest is expected in the room today.</param>
/// <param name="EarlyCheckIn">That guest asked for an early check-in.</param>
/// <param name="MakeUpRoom">The guest in the room asked for it to be made up.</param>
/// <param name="NotReadyArrivalsOfType">Today's arrivals in rooms of the task's room type that are not ready yet.</param>
/// <param name="Age">How long the task has been waiting.</param>
internal sealed record PriorityInputs(
    CleaningTaskType Type, bool Vip, bool ArrivalToday, bool EarlyCheckIn, bool MakeUpRoom, int NotReadyArrivalsOfType, TimeSpan Age);

/// <summary>One part of a score: what it is (<c>type</c>, <c>vip</c>, <c>arrival</c>, <c>earlyCheckIn</c>, <c>makeUpRoom</c>, <c>demand</c>, <c>age</c>) and its points.</summary>
internal sealed record PriorityReason(string Code, int Points);

internal sealed record PriorityResult(int Score, IReadOnlyList<PriorityReason> Reasons);

/// <summary>
/// H5 in full (task 5.8): the priority score is a pure, deterministic function of its inputs — the same inputs always give
/// the same score, and the score explains itself as the sum of its reasons. Base by type (departure 50, touch-up 40,
/// guest request 30, stayover 20), VIP +20, arrival today +30, early check-in +40, make up room +15, room type demand +5
/// for each not-ready arrival of the type beyond the first (at most +15), age +1 per 30 minutes waiting (at most +10).
/// </summary>
internal static class PriorityScore
{
    public const int DemandStep = 5;
    public const int DemandCap = 15;
    public const int AgeCap = 10;
    public static readonly TimeSpan AgeStep = TimeSpan.FromMinutes(30);

    public static PriorityResult Compute(PriorityInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var reasons = new List<PriorityReason> { new("type", Priority.Of(inputs.Type, vip: false)) };
        void Add(bool when, string code, int points)
        {
            if (when && points > 0)
            {
                reasons.Add(new PriorityReason(code, points));
            }
        }

        Add(inputs.Vip, "vip", Priority.VipBonus);
        Add(inputs.ArrivalToday, "arrival", Priority.ArrivalBonus);
        Add(inputs.EarlyCheckIn, "earlyCheckIn", Priority.EarlyCheckInBonus);
        Add(inputs.MakeUpRoom, "makeUpRoom", Priority.MakeUpRoomBonus);
        Add(inputs.NotReadyArrivalsOfType >= 2, "demand", Math.Min(DemandCap, DemandStep * (inputs.NotReadyArrivalsOfType - 1)));
        Add(inputs.Age > TimeSpan.Zero, "age", Math.Min(AgeCap, (int)(inputs.Age.Ticks / AgeStep.Ticks)));
        return new PriorityResult(reasons.Sum(reason => reason.Points), reasons);
    }
}
