using System.Globalization;
using System.Net;
using HospitalityOS.IntegrationTests;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>
/// The per-stay request limit (owner, 2026-12-25): 5 guest requests in 15 minutes, 10 open at a time; counted and inserted
/// under a lock on the stay's gate row; staff requests are not limited; the guest gets a code the app turns into its own text.
/// </summary>
public sealed class LimitTests(PostgresFixture database)
{
    [Fact]
    public async Task Guest_requests_are_limited_per_stay_with_429_and_retry_after_while_staff_requests_are_not()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var stay = await InHouseAsync(hotel, rooms[0]);
        var neighbourStay = await InHouseAsync(hotel, rooms[1]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var neighbour = await GuestAppAsync(hotel, neighbourStay);

        for (var index = 0; index < 5; index++)
        {
            Assert.Equal(HttpStatusCode.Created, (await GuestRequestAsync(guest, "Other", $"Question {index}")).Status);
        }

        var refused = await GuestRequestAsync(guest, "Other", "One more question");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.Status);
        Assert.Equal("guest-services.too_many_requests", refused.Code);
        Assert.InRange(int.Parse(refused.Headers.RetryAfter!.ToString(), CultureInfo.InvariantCulture), 1, 900);
        Assert.Equal(5L, await CountAsync(stay));

        // The limit is per stay: the neighbour is not affected …
        Assert.Equal(HttpStatusCode.Created, (await GuestRequestAsync(neighbour, "Towels")).Status);

        // … and staff entering requests for the guest (a phone call) are never limited.
        for (var index = 0; index < 3; index++)
        {
            Assert.Equal(HttpStatusCode.Created, (await StaffRequestAsync(hotel.Desk, new { category = "Other", roomId = rooms[0], description = $"Phone {index}" })).Status);
        }

        Assert.Equal(8L, await CountAsync(stay));
    }

    [Fact]
    public async Task Break_parallel_guest_requests_cannot_all_pass_the_stay_limit()
    {
        var hotel = await database.StayHotelAsync(Token);
        var stay = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);

        // Twelve at once, each with its own idempotency key: without the lock every one would count four or fewer rows and pass.
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(index => GuestRequestAsync(guest, "Other", $"Burst {index}")));

        Assert.Equal(5, responses.Count(response => response.Status == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(response => response.Status == HttpStatusCode.TooManyRequests));
        Assert.Equal(5L, await CountAsync(stay));
    }

    private Task<long> CountAsync(Guid stay) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.service_requests WHERE stay_id = @s", Token, ("s", stay));
}
