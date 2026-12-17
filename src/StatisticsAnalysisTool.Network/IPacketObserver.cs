namespace StatisticsAnalysisTool.Network;

/// <summary>
/// AlbionHub: sees every decoded packet before SAT's own handlers run, and every encrypted packet that was skipped.
/// Called on the capture thread: copy what you need and return; never change the parameters.
/// </summary>
public interface IPacketObserver
{
    void OnRequest(short operationCode, System.Collections.Generic.IReadOnlyDictionary<byte, object> parameters);

    void OnResponse(short operationCode, System.Collections.Generic.IReadOnlyDictionary<byte, object> parameters);

    void OnEvent(short eventCode, System.Collections.Generic.IReadOnlyDictionary<byte, object> parameters);

    void OnEncrypted();
}
