using StatisticsAnalysisTool.PhotonPackageParser;
using System.Globalization;

namespace StatisticsAnalysisTool.Network;

internal sealed class AlbionParser : PhotonParser
{
    private readonly HandlersCollection _handlers = new();
    private readonly List<IPacketObserver> _observers = [];

    public void AddHandler<TPacket>(PacketHandler<TPacket> handler)
    {
        _handlers.Add(handler);
    }

    /// <summary>AlbionHub: sees every packet next to the handlers, without replacing any of them.</summary>
    public void AddObserver(IPacketObserver observer)
    {
        _observers.Add(observer);
    }

    private void Notify(Action<IPacketObserver> call)
    {
        foreach (var observer in _observers)
        {
            try
            {
                call(observer);
            }
            catch
            {
                // an observer must never break the capture
            }
        }
    }

    protected override void OnEncrypted()
    {
        Notify(o => o.OnEncrypted());
    }

    protected override void OnEvent(byte code, Dictionary<byte, object> parameters)
    {
        short eventCode = ParseEventCode(parameters);

        if (eventCode <= -1)
        {
            return;
        }

        var eventPacket = new EventPacket(eventCode, parameters);

        Notify(o => o.OnEvent(eventCode, parameters));
        _ = _handlers.HandleAsync(eventPacket);
    }

    protected override void OnRequest(byte operationCodeByte, Dictionary<byte, object> parameters)
    {
        short operationCode = ParseOperationCode(parameters);

        if (operationCode <= -1)
        {
            return;
        }

        var requestPacket = new RequestPacket(operationCode, parameters);

        Notify(o => o.OnRequest(operationCode, parameters));
        _ = _handlers.HandleAsync(requestPacket);
    }

    protected override void OnResponse(byte operationCodeByte, short returnCode, string debugMessage, Dictionary<byte, object> parameters)
    {
        short operationCode = ParseOperationCode(parameters);

        if (operationCode <= -1)
        {
            return;
        }

        var responsePacket = new ResponsePacket(operationCode, parameters);

        Notify(o => o.OnResponse(operationCode, parameters));
        _ = _handlers.HandleAsync(responsePacket);
    }

    private static short ParseOperationCode(Dictionary<byte, object> parameters)
    {
        return ParsePhotonCode(parameters, 253);
    }

    private static short ParseEventCode(Dictionary<byte, object> parameters)
    {
        return ParsePhotonCode(parameters, 252);
    }

    private static short ParsePhotonCode(Dictionary<byte, object> parameters, byte parameterKey)
    {
        if (!parameters.TryGetValue(parameterKey, out object value))
        {
            return -1;
        }

        try
        {
            return checked((short) Convert.ToInt32(value, CultureInfo.InvariantCulture));
        }
        catch
        {
            return -1;
        }
    }
}
