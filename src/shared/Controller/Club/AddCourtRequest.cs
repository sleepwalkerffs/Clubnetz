using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.Club;

/// <summary>A new court. Without a sport it is for the club's main sport; without <c>IsIndoor</c> it is indoors when its sport is played indoors.</summary>
public record AddCourtRequest(string Name, string Alias, bool? IsIndoor = null, Sport? Sport = null);
