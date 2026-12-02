using System;
using System.Collections.Generic;
using HMExcelConfig;
using UnityEngine;

public partial class Sample_KeyConfigCategory : ExcelConfigCategoryBase
{
    private static Sample_KeyConfigCategory _instance;
    public static Sample_KeyConfigCategory Instance => _instance;
    private readonly Dictionary<string, Sample_KeyConfig> _configMap = new Dictionary<string, Sample_KeyConfig>();
    public Dictionary<string, Sample_KeyConfig> ConfigMap => this._configMap;
    public int AllConfigCount => this._configMap.Count;
    
    public Sample_KeyConfigCategory()
    {
        this.dataPath = "Assets/Bundles/Config/Sample_KeyConfig.bytes";
        this.haveVariant = false;
        this.VariantNames = new string[] {};
        Sample_KeyConfigCategory._instance = this;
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
                    List<Sample_KeyConfig> configs =
                        ProtoBuf.Serializer.Deserialize<List<Sample_KeyConfig>>(ms);
                   
                    for (var i = 0; i < configs.Count; i++)
                    {
                        var config = configs[i];

                        if (_configMap.ContainsKey(config.Id))
                            Debug.LogError($"配置表 Sample_KeyConfig 中有相同Id:{config.Id.ToString()}");
                        else
                        {
                            _configMap.Add(config.Id, config);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"解析 Sample_KeyConfig 时发生错误:" + e);
                return false;
            }
        }

        this.AfterInit();
        return true;
    }

    public Sample_KeyConfig GetConfig(string id)
    {
        if (this._configMap.ContainsKey(id))
        {
            return this._configMap[id];
        }

        return null;
    }

   
}