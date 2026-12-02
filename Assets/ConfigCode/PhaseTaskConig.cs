using System.Collections.Generic;
using ProtoBuf;
using HMExcelConfig;

/// <summary> 数据来源:PhaseTaskConig </summary>
[ProtoContract]
public class PhaseTaskConig:IExcelConfig
{
    /// <summary>阶段Id（无意义）</summary>
    [ProtoMember(1)]
    public string Id { get; set; }
    /// <summary>对应的阶段任务id</summary>
    [ProtoMember(2)]
    public string CycleType { get; set; }
    /// <summary>阶段id</summary>
    [ProtoMember(3)]
    public int phaseId { get; set; }
    /// <summary>需要的进度值</summary>
    [ProtoMember(4)]
    public int NeedPro { get; set; }
    /// <summary>奖励id</summary>
    [ProtoMember(5)]
    public string AwardId { get; set; }
    /// <summary>奖励数量</summary>
    [ProtoMember(6)]
    public int AwardNum { get; set; }
}