using Microsoft.Extensions.Logging;
using Moq;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Tests.TestDoubles;

namespace SelfService.Tests.Builders;

public class DemoRecordingServiceBuilder
{
    private IDemoRecordingRepository _demoRecordingsRepository = Dummy.Of<IDemoRecordingRepository>();

    public DemoRecordingServiceBuilder WithDemoRecordingRepository(IDemoRecordingRepository repository)
    {
        _demoRecordingsRepository = repository;
        return this;
    }

    public DemoRecordingService Build() => new(
        Mock.Of<ILogger<DemoRecordingService>>(),
        _demoRecordingsRepository,
        Dummy.Of<IContentRepository>()
    );

    public static implicit operator DemoRecordingService(DemoRecordingServiceBuilder builder) => builder.Build();
}
