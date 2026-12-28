using Mirror;
using TMPro;
using UnityEngine;

namespace VRFPSKit
{
    public class DamageableHealthTextUI : MonoBehaviour
    {
        public TMP_Text text;
        public Damageable damageable;

        void Start()
        {
            // 如果是本地玩家，自动查找网络玩家身上的 Damageable 组件
            if (damageable == null)
            {
                // 方式1：通过标签查找（确保你的网络玩家预制件有 "Player" 标签）
                GameObject player = GameObject.FindGameObjectWithTag("Player");
                if (player != null)
                    damageable = player.GetComponent<Damageable>();
            }
        }

        void Update()
        {
            if (damageable == null || text == null)
                return;

            int health = (int)damageable.health;
            string healthText = health > 0 ? $"{health} HP" : "Dead";
            text.text = healthText;
        }
    }
}