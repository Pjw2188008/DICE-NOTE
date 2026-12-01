using System;
using System.Collections.Generic;
using UnityEngine;

namespace DiceNote
{
    [CreateAssetMenu(menuName = "DICE NOTE/증강 목록")]
    public sealed class AugmentCatalog : ScriptableObject
    {
        [SerializeField] private AugmentDefinition[] definitions;

        internal AugmentData[] GetData()
        {
            var list = new List<AugmentData>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (AugmentDefinition definition in definitions)
            {
                if (definition == null)
                    continue;
                AugmentData data = definition.GetData();
                if (string.IsNullOrWhiteSpace(data.Id) || !ids.Add(data.Id))
                    throw new InvalidOperationException("증강 ID는 비어 있지 않고 서로 달라야 합니다.");
                list.Add(data);
            }
            return list.ToArray();
        }

        internal Sprite GetIcon(string id)
        {
            foreach (AugmentDefinition definition in definitions)
                if (definition != null && definition.Id == id)
                    return definition.Icon;
            return null;
        }
    }
}
