using System.ComponentModel.DataAnnotations;

namespace SelfService.Infrastructure.Api.Capabilities;

public class NewVpcPeeringRequest
{
    [Required]
    public string? region { get; set; } = null;
}
