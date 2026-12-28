namespace SelfService.Domain.Exceptions;

public class UnsupportedVpcPeeringRegionException : Exception
{
    public UnsupportedVpcPeeringRegionException(string message)
        : base(message) { }
}

public class AwsAccountNotReadyException : Exception
{
    public AwsAccountNotReadyException(string message)
        : base(message) { }
}

public class VpcPeeringAlreadyExistsException : Exception
{
    public VpcPeeringAlreadyExistsException(string message)
        : base(message) { }
}
