using System;
using System.Collections.Generic;
using HMExcelConfig;
using UnityEngine;

public partial class PhaseTaskConigCategory : ExcelConfigCategoryBase
{
    private static PhaseTaskConigCategory _instance;
    public static PhaseTaskConigCategory Instance => _instance;
    private readonly Dictionary<string, PhaseTaskConig> _configMap = new Dictionary<string, PhaseTaskConig>();
    public Dictionary<string, PhaseTaskConig> ConfigMap => this._configMap;
    public int AllConfigCount => this._configMap.Count;
    
    public PhaseTaskConigCategory()
    {
        this.dataPath = "Assets/Bundles/Config/PhaseTaskConig.bytes";
        this.haveVariant = false;
        this.VariantNames = new string[] {};
        PhaseTaskConigCategory._instance = this;
    }
        

    public override bool Init(byte[] datas)
    {
        this.BeforeInit();
        _configMap.Clear();
        if (datas.Length > 0)
        {
            try
            {
                using (var ms = new System.IO.MemoryStream(datas))
                {
                    ms.Position = 0;
                    List<PhaseTaskConig> configs =
                        ProtoBuf.Serializer.Deserialize<List<PhaseTaskConig>>(ms);
                   
                    for (var i = 0; i < configs.Count; i++)
                    {
                        var config = configs[i];

                        if (_configMap.ContainsKey(config.Id))
                            Debug.LogError($"配置表 PhaseTaskConig 中有相同Id:{config.Id.ToString()}");
                        else
                        {
                            _configMap.Add(config.Id, config);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"解析 PhaseTaskConig 时发生错误:" + e);
                return false;
            }
        }

        this.AfterInit();
        return true;
    }

    public PhaseTaskConig GetConfig(string id)
    {
        if (this._configMap.ContainsKey(id))
        {
            return this._configMap[id];
        }

        return null;
    }

   
}