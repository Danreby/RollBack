//
//SpringBone.cs for unity-chan!
//
//Original Script is here:
//ricopin / SpringBone.cs
//Rocket Jump : http://rocketjump.skr.jp/unity3d/109/
//https://twitter.com/ricopin416
//
//Revised by N.Kobayashi 2014/06/20
//
using UnityEngine;
using System.Collections;

namespace UnityChan
{
	public class SpringBone : MonoBehaviour
	{
		//次のボーン
		public Transform child;

		//ボーンの向き
		public Vector3 boneAxis = new Vector3 (-1.0f, 0.0f, 0.0f);
		public float radius = 0.05f;

		//各SpringBoneに設定されているstiffnessForceとdragForceを使用するか？
		public bool isUseEachBoneForceSettings = false; 

		//バネが戻る力
		public float stiffnessForce = 0.01f;

		//力の減衰力
		public float dragForce = 0.4f;
		public Vector3 springForce = new Vector3 (0.0f, -0.0001f, 0.0f);
		public SpringCollider[] colliders;
		public bool debug = true;
		//Kobayashi:Thredshold Starting to activate activeRatio
		public float threshold = 0.01f;
		private float springLength;
		private Quaternion localRotation;
		private Transform trs;
		private Vector3 currTipPos;
		private Vector3 prevTipPos;
		//Kobayashi
		private Transform org;
		//Kobayashi:Reference for "SpringManager" component with unitychan 
		private SpringManager managerRef;

		private void Awake ()
		{
			trs = transform;
			localRotation = transform.localRotation;
			//Kobayashi:Reference for "SpringManager" component with unitychan
			// GameObject.Find("unitychan_dynamic").GetComponent<SpringManager>();
			managerRef = GetParentSpringManager (transform);
		}

		private SpringManager GetParentSpringManager (Transform t)
		{
			var springManager = t.GetComponent<SpringManager> ();

			if (springManager != null)
				return springManager;

			if (t.parent != null) {
				return GetParentSpringManager (t.parent);
			}

			return null;
		}

		private void Start ()
		{
			springLength = Vector3.Distance (trs.position, child.position);
			currTipPos = child.position;
			prevTipPos = child.position;
			previousPivot = trs.position;
		}

		// RollBack: a versão original somava a mesma força e o mesmo amortecimento a cada frame, então o
		// cabelo ficava mole a 30 FPS, duro a 144 FPS, e com o jogo pausado (dt = 0) virava NaN.
		// Aqui os valores valem "por passo de 1/60 s" (a taxa em que foram ajustados) e são
		// corrigidos pelo tempo real do frame; frames longos são divididos em passos menores, com a
		// raiz da mecha andando um pedaço em cada passo.
		private const float ReferenceRate = 60f;
		private const int MaxSteps = 6;
		private float previousStep = 1f;
		private Vector3 previousPivot;

		public void UpdateSpring ()
		{
			UpdateSpring (Time.deltaTime);
		}

		public void UpdateSpring (float deltaTime)
		{
			org = trs;
			//回転をリセット
			trs.localRotation = localRotation;

			float frames = Mathf.Min (deltaTime * ReferenceRate, MaxSteps);
			if (frames > 1e-4f) {
				int steps = Mathf.CeilToInt (frames);
				float step = frames / steps;
				Vector3 pivot = trs.position;
				for (int s = 1; s <= steps; s++)
					Integrate (step, Vector3.Lerp (previousPivot, pivot, (float)s / steps));
				previousPivot = pivot;
			}

			//回転を適用；
			Vector3 toTip = currTipPos - trs.position;
			if (toTip.sqrMagnitude < 1e-12f)
				return;
			Vector3 aimVector = trs.TransformDirection (boneAxis);
			Quaternion aimRotation = Quaternion.FromToRotation (aimVector, toTip);
			//Kobayahsi:Lerp with mixWeight
			Quaternion secondaryRotation = aimRotation * trs.rotation;
			trs.rotation = Quaternion.Lerp (org.rotation, secondaryRotation, managerRef.dynamicRatio);
		}

		// Verlet com correção de tempo; step = duração do passo em unidades de 1/60 s (0..1]
		private void Integrate (float step, Vector3 pivot)
		{
			Vector3 force = trs.rotation * (boneAxis * stiffnessForce) + springForce;
			Vector3 velocity = (currTipPos - prevTipPos) / previousStep;
			velocity *= Mathf.Pow (Mathf.Clamp01 (1f - dragForce), step);

			Vector3 temp = currTipPos;
			currTipPos += velocity * step + force * (step * step);

			//長さを元に戻す
			currTipPos = ((currTipPos - pivot).normalized * springLength) + pivot;

			//衝突判定
			for (int i = 0; i < colliders.Length; i++) {
				Vector3 center = colliders [i].transform.position;
				float reach = radius + colliders [i].radius;
				if ((currTipPos - center).sqrMagnitude <= reach * reach) {
					currTipPos = center + ((currTipPos - center).normalized * reach);
					currTipPos = ((currTipPos - pivot).normalized * springLength) + pivot;
				}
			}

			prevTipPos = temp;
			previousStep = step;
		}

		private void OnDrawGizmos ()
		{
			if (debug) {
				Gizmos.color = Color.yellow;
				Gizmos.DrawWireSphere (currTipPos, radius);
			}
		}
	}
}
