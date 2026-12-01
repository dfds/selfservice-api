using SelfService.Domain.Models;
using SelfService.Infrastructure.Api.Demos;

namespace SelfService.Domain.Services;

public class DemoRecordingService : IDemoRecordingService
{
    private readonly ILogger<DemoRecordingService> _logger;
    private readonly IDemoRecordingRepository _demoRecordingsRepository;
    private readonly IContentRepository _contentRepository;

    public DemoRecordingService(
        ILogger<DemoRecordingService> logger,
        IDemoRecordingRepository demoRecordingsRepository,
        IContentRepository contentRepository
    )
    {
        _logger = logger;
        _demoRecordingsRepository = demoRecordingsRepository;
        _contentRepository = contentRepository;
    }

    public async Task<IEnumerable<DemoRecording>> GetAllDemoRecordings() => await _demoRecordingsRepository.GetAll();

    public async Task<DemoRecording> GetDemoRecordingById(DemoRecordingId demoId) =>
        await _demoRecordingsRepository.FindById(demoId)
        ?? throw new KeyNotFoundException($"Demo with id '{demoId}' not found.");

    [TransactionalBoundary]
    public async Task<DemoRecording> AddDemoRecording(DemoRecording demo)
    {
        await _demoRecordingsRepository.Add(demo);
        var attachments = new List<ContentAttachmentInput>();
        if (!string.IsNullOrWhiteSpace(demo.RecordingUrl))
            attachments.Add(new(null, demo.RecordingUrl, ContentAttachmentType.Recording, "Demo recording"));
        if (!string.IsNullOrWhiteSpace(demo.SlidesUrl))
            attachments.Add(new(null, demo.SlidesUrl, ContentAttachmentType.Document, "Demo slides"));
        var item = ContentItem.Create(
            ContentType.Event,
            demo.Title,
            demo.Description,
            demo.RecordingDate,
            demo.CreatedBy,
            demo.CreatedAt,
            ContentStatus.Published,
            attachments: attachments,
            id: ContentItemId.Parse(demo.Id.ToString())
        );
        await _contentRepository.Add(item);
        _logger.LogInformation("Created shared Event {EventId} for DemoRecording {DemoId}", item.Id, demo.Id);
        return demo;
    }

    [TransactionalBoundary]
    public async Task UpdateDemoRecording(DemoRecordingId demoId, DemoRecordingUpdateRequest updateRequest)
    {
        var demo = await GetDemoRecordingById(demoId);
        demo.Update(updateRequest);
    }

    [TransactionalBoundary]
    public async Task DeleteDemoRecording(DemoRecordingId demoId) => await _demoRecordingsRepository.Remove(demoId);
}
