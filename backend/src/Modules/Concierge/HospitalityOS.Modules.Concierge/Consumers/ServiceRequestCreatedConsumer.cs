using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Contracts;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Concierge.Consumers;

/// <summary>
/// A guest wrote a request in the guest app (task 3.6, ADR-0030): queue its text for translation. Only a job row — the
/// provider is called by the translation job, so GuestServices' event loop never waits for an AI provider. The event
/// carries no text (personal data stays in GuestServices); the job asks for it. Staff requests are not translated.
/// </summary>
internal sealed class ServiceRequestCreatedConsumer(ConciergeDbContext db, IClock clock) : IIntegrationEventHandler<ServiceRequestCreated>
{
    public async Task HandleAsync(ServiceRequestCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || integrationEvent.Channel is not ("GuestApp" or "Concierge") || string.IsNullOrWhiteSpace(integrationEvent.Language)
            || await db.Jobs.AnyAsync(job => job.SourceType == TranslationSources.ServiceRequest && job.SourceId == integrationEvent.RequestId, cancellationToken))
        {
            return;
        }

        db.Jobs.Add(TranslationJob.For(context.TenantId, propertyId, TranslationSources.ServiceRequest, integrationEvent.RequestId, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
    }
}
