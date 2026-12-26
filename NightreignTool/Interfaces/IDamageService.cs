namespace NightreignTool.Interfaces;

public interface IDamageService
{
    void ToggleDamageMultiplier(bool isEnabled, float outgoing, float incoming);
    void SetOutgoingMultiplier(float value);
    void SetIncomingMultiplier(float value);

    /// <summary>Whose hits count as the player's too: the creature he plays; 0: nobody's.</summary>
    void SetBody(nint who);
    void SetPoiseOutgoingMultiplier(float value);
    void SetPoiseIncomingMultiplier(float value);
    void TogglePoiseDamageMultiplier(bool isEnabled, float outgoing, float incoming);
}
