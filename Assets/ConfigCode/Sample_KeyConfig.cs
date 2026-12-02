using System.Collections.Generic;
using ProtoBuf;
using HMExcelConfig;

/// <summary> 数据来源:Sample_KeyConfig </summary>
[ProtoContract]
public class Sample_KeyConfig:IExcelConfig
{
    /// <summary>文本键</summary>
    [ProtoMember(1)]
    public string Id { get; set; }
    /// <summary>显示名称</summary>
    [ProtoMember(2)]
    public string Name { get; set; }
    /// <summary>条目单价</summary>
    [ProtoMember(3)]
    public int Price { get; set; }
}