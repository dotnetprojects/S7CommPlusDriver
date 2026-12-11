namespace S7CommPlusDriver
{
    /// <summary>Controller memory areas supported by the raw byte API.</summary>
    public enum S7CommPlusMemoryArea
    {
        Inputs = Ids.NativeObjects_theIArea_Rid,
        Outputs = Ids.NativeObjects_theQArea_Rid,
        Markers = Ids.NativeObjects_theMArea_Rid
    }
}
