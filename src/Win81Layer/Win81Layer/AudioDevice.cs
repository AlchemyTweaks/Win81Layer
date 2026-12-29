namespace Win81Layer;

public sealed class AudioDevice
{
	public string Id { get; init; } = "";

	public string Name { get; init; } = "";

	public bool IsDefault { get; init; }

	// What Windows says it is: the form of its plug (-1: unknown) and the bus it hangs on.
	public int Plug { get; init; } = -1;

	public string Bus { get; init; } = "";

	public override string ToString()
	{
		return Name;
	}
}
