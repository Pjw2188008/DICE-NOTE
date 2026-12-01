using System;
using UnityEngine;

namespace DiceNote
{
    public enum AugmentFamily { Expansion, Attack, Defense, Dice, Rule }

    public enum AugmentEffect
    {
        Straight, Square, Edge, Frontier, Steady,
        Infiltrate, Focus, Breakthrough, Eraser, Retake,
        DefenseLine, Bastion, SafeZone, ReinforcedReclaim, LastReclaim,
        Lucky, Balance, Copy, Reroll, Carry,
        Diagonal, Outpost, Patch, Center, Border
    }

    [CreateAssetMenu(menuName = "DICE NOTE/증강")]
    public sealed class AugmentDefinition : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField, TextArea, Tooltip("수치 표기에는 {min}, {max}, {bonus}, {attack}, {protect}, {duration}, {points}, {cap}을 사용할 수 있습니다.")]
        private string description;
        [SerializeField] private AugmentFamily family;
        [SerializeField] private AugmentEffect effect;
        [SerializeField] private Sprite icon;
        [SerializeField] private bool appearsInDraft = true;
        [SerializeField, Min(1)] private int uses = 1;
        [SerializeField, Range(1, 6)] private int minimumDie = 1;
        [SerializeField, Range(1, 6)] private int maximumDie = 6;
        [SerializeField, Range(0, 8)] private int bonus;
        [SerializeField, Range(1, 8)] private int attack = 1;
        [SerializeField, Range(1, 8)] private int protect = 1;
        [SerializeField, Min(0), Tooltip("0이면 경기 종료까지 보호합니다. 1이면 다음 라운드 종료까지 보호합니다.")]
        private int duration;
        [SerializeField, Min(1)] private int points = 1;
        [SerializeField, Min(1)] private int cap = 3;

        internal Sprite Icon => icon;
        internal string Id => id;

        internal AugmentData GetData() => new AugmentData
        {
            Id = id, Name = displayName, Description = description, Family = family, Effect = effect,
            Appears = appearsInDraft, Uses = Math.Max(1, uses), Min = Mathf.Clamp(minimumDie, 1, 6),
            Max = Mathf.Clamp(maximumDie, Mathf.Clamp(minimumDie, 1, 6), 6), Bonus = Mathf.Clamp(bonus, 0, 8),
            Attack = Mathf.Clamp(attack, 1, 8), Protect = Mathf.Clamp(protect, 1, 8),
            Duration = Mathf.Clamp(duration, 0, 1000), Points = Mathf.Clamp(points, 1, 1000), Cap = Mathf.Clamp(cap, 1, 1000)
        };
    }

    [Serializable]
    internal sealed class AugmentData
    {
        public string Id, Name, Description;
        public AugmentFamily Family;
        public AugmentEffect Effect;
        public bool Appears;
        public int Uses, Min, Max, Bonus, Attack, Protect, Duration, Points, Cap;

        public bool Passive => Effect == AugmentEffect.Center || Effect == AugmentEffect.Border;
        public bool Dice => Effect >= AugmentEffect.Lucky && Effect <= AugmentEffect.Carry;
        public bool PureProtection => Effect >= AugmentEffect.DefenseLine && Effect <= AugmentEffect.SafeZone;
        public bool Offensive => Effect >= AugmentEffect.Infiltrate && Effect <= AugmentEffect.Retake;

        public string Explain()
        {
            string template = Description ?? "";
            string text = template.Replace("{min}", Min.ToString()).Replace("{max}", Max.ToString())
                .Replace("{bonus}", Bonus.ToString()).Replace("{attack}", Attack.ToString())
                .Replace("{protect}", Protect.ToString())
                .Replace("{duration}", Duration == 0 ? "경기 종료까지" : $"현재 라운드부터 {Duration}라운드 뒤 종료까지")
                .Replace("{points}", Points.ToString()).Replace("{cap}", Cap.ToString());
            if (!Passive && ((Min > 1 && !template.Contains("{min}")) || (Max < 6 && !template.Contains("{max}"))))
                text += $"\n주사위 조건 {Min}~{Max}";
            return text;
        }

        public static string FamilyName(AugmentFamily family) => family switch
        {
            AugmentFamily.Expansion => "확장",
            AugmentFamily.Attack => "공격",
            AugmentFamily.Defense => "방어",
            AugmentFamily.Dice => "주사위",
            _ => "규칙 변화"
        };
    }
}
