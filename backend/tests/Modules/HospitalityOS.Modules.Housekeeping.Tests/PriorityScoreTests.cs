using HospitalityOS.Modules.Housekeeping.Domain;

namespace HospitalityOS.Modules.Housekeeping.Tests;

/// <summary>Task 5.8 (H5 in full): the priority score is deterministic from its inputs and explains itself.</summary>
public sealed class PriorityScoreTests
{
    [Theory]
    [InlineData("Departure", false, false, false, false, 0, 0, 50)]
    [InlineData("Departure", true, true, false, false, 1, 0, 100)] // the existing H5 example: departure + VIP + arrival today
    [InlineData("Departure", true, true, true, false, 1, 0, 140)] // + early check-in
    [InlineData("Stayover", false, false, false, true, 0, 0, 35)] // stayover + make up room
    [InlineData("Departure", false, true, false, false, 2, 0, 85)] // two dirty arrivals of the type: +5
    [InlineData("Departure", false, true, false, false, 9, 0, 95)] // demand at most +15
    [InlineData("Request", false, false, false, false, 0, 29, 30)] // under 30 minutes: no age points
    [InlineData("Request", false, false, false, false, 0, 95, 33)] // 3 × 30 minutes
    [InlineData("TouchUp", false, false, false, false, 0, 24 * 60, 50)] // age at most +10
    public void H5_score_examples(string type, bool vip, bool arrival, bool early, bool makeUp, int demand, int ageMinutes, int expected)
    {
        var result = PriorityScore.Compute(new PriorityInputs(Enum.Parse<CleaningTaskType>(type), vip, arrival, early, makeUp, demand, TimeSpan.FromMinutes(ageMinutes)));
        Assert.Equal(expected, result.Score);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    [InlineData(2026)]
    public void H5_deterministic_explained_by_its_reasons_and_never_lower_for_more_reasons(int seed)
    {
        var random = new Random(seed);
        var types = Enum.GetValues<CleaningTaskType>();
        for (var i = 0; i < 1000; i++)
        {
            var inputs = new PriorityInputs(
                types[random.Next(types.Length)], random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0, random.Next(2) == 0, random.Next(0, 6),
                TimeSpan.FromMinutes(random.Next(0, 600)));
            var result = PriorityScore.Compute(inputs);

            Assert.Equal(result.Score, PriorityScore.Compute(inputs with { }).Score); // same inputs, same score
            Assert.Equal(result.Score, result.Reasons.Sum(reason => reason.Points)); // the reasons are the score
            Assert.Equal(result.Reasons.Count, result.Reasons.Select(reason => reason.Code).Distinct().Count());
            Assert.True(PriorityScore.Compute(inputs with { Vip = true }).Score >= result.Score);
            Assert.True(PriorityScore.Compute(inputs with { ArrivalToday = true }).Score >= result.Score);
            Assert.True(PriorityScore.Compute(inputs with { NotReadyArrivalsOfType = inputs.NotReadyArrivalsOfType + 1 }).Score >= result.Score);
            Assert.True(PriorityScore.Compute(inputs with { Age = inputs.Age + TimeSpan.FromMinutes(30) }).Score >= result.Score);
        }
    }
}
