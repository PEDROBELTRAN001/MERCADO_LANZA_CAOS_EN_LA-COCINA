using System.Collections.Generic;
using UnityEngine;

// Caída visual: el collider y la raíz de navegación permanecen verticales.
public class MarketReaction : MonoBehaviour
{
    public bool Fallen => fallRemaining > 0;
    public int Mood { get; set; }
    public bool AlwaysShow { get; set; }
    private float fallRemaining, cooldown;
    private readonly List<Transform> visuals = new List<Transform>();
    private readonly List<Vector3> positions = new List<Vector3>();
    private readonly List<Quaternion> rotations = new List<Quaternion>();
    private Vector3 previous;
    private float speed, bubblePhase;
    private Texture2D[] faces;
    private void Start()
    {
        previous = transform.position;
        bubblePhase=Random.Range(0f,9f);
        foreach (Transform child in transform)
            if (child.name != "Hand" && child.GetComponent<Camera>() == null && child.GetComponentInChildren<Renderer>() != null)
            { visuals.Add(child); positions.Add(child.localPosition); rotations.Add(child.localRotation); }
    }
    private void Update()
    {
        speed = (transform.position - previous).magnitude / Mathf.Max(.001f, Time.deltaTime); previous = transform.position;
        if (!PlayerController.GameplayActive) return;
        cooldown = Mathf.Max(0, cooldown - Time.deltaTime);
        bool wasFallen=Fallen;
        fallRemaining = Mathf.Max(0, fallRemaining - Time.deltaTime);
        if (wasFallen && !Fallen) Restore();
        if (fallRemaining <= 0)
        {
            var npc=GetComponent<MarketPedestrian>();
            if(npc!=null && (!npc.CustomerControlled || npc.Agent!=null && npc.Agent.velocity.sqrMagnitude>.01f))
            {
                float walking=npc.Agent!=null?Mathf.Clamp01(npc.Agent.velocity.magnitude/1.5f):0;
                for(int i=0;i<visuals.Count;i++)if(visuals[i]!=null)
                {
                    visuals[i].localPosition=positions[i]+Vector3.up*(Mathf.Sin(Time.time*(walking>.1f?12f:2f))*(.006f+walking*.025f));
                    visuals[i].localRotation=rotations[i]*Quaternion.Euler(0,0,Mathf.Sin(Time.time*6)*walking*2);
                }
            }
            return;
        }
        float age = 2f - fallRemaining;
        float weight = Mathf.Min(Mathf.Clamp01(age / .22f), Mathf.Clamp01(fallRemaining / .5f));
        for (int i=0; i<visuals.Count; i++) if (visuals[i] != null)
        {
            visuals[i].localRotation = rotations[i] * Quaternion.Euler(0,0,78f * weight);
            visuals[i].localPosition = positions[i] + Vector3.up * (.12f * Mathf.Sin(weight * Mathf.PI));
        }
    }
    public void ResetReaction(){Restore();fallRemaining=cooldown=0;}
    public bool Fall()
    {
        if (!PlayerController.GameplayActive || cooldown > 0) return false;
        fallRemaining = 2f; cooldown = 6f; return true;
    }
    private void OnTriggerEnter(Collider other)
    {
        if (!PlayerController.GameplayActive || cooldown > 0 || GetComponent<MarketPedestrian>() == null) return;
        var npc = other.GetComponentInParent<MarketPedestrian>();
        var player = other.GetComponentInParent<PlayerController>();
        if (npc == null && player == null || other.transform.IsChildOf(transform)) return;
        if (player != null && (player.IsDetained || player.MovementDirection.sqrMagnitude < .1f)) return;
        if (player == null && speed < .65f && (npc.Agent == null || npc.Agent.velocity.sqrMagnitude < .5f)) return;
        var reaction = player != null ? player.GetComponent<MarketReaction>() : npc.GetComponent<MarketReaction>();
        if (reaction == null && player != null) reaction = player.gameObject.AddComponent<MarketReaction>();
        if (reaction != null && reaction.Fallen) return;
        if (Fall()) reaction?.Fall();
    }
    private void Restore()
    {
        for(int i=0;i<visuals.Count;i++) if(visuals[i]!=null)
        { visuals[i].localPosition=positions[i]; visuals[i].localRotation=rotations[i]; }
    }
    private void OnDisable(){Restore();fallRemaining=cooldown=0;}
    private void OnGUI()
    {
        if (!PlayerController.GameplayActive) return;
        var worker=MarketLife.Instance!=null?MarketLife.Instance.Worker:null;
        if(worker==null || Vector3.Distance(worker.transform.position,transform.position)>16f) return;
        if(!AlwaysShow && !Fallen && (Time.time+bubblePhase)%9f>3.4f) return;
        var camera=worker.viewCamera!=null?worker.viewCamera:Camera.main;if(camera==null)return;
        var bounds=new Bounds(transform.position,Vector3.zero);
        foreach(var r in GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
        var p=camera.WorldToScreenPoint(new Vector3(transform.position.x,bounds.max.y+.4f,transform.position.z));
        if(p.z<=0 || !camera.pixelRect.Contains(new Vector2(p.x,p.y)))return;
        if(faces==null){faces=new Texture2D[5];for(int i=0;i<5;i++)faces[i]=Face(i);}
        float s=42f*Mathf.Clamp(Screen.height/1080f,.7f,1.2f);
        var rect=new Rect(p.x-s/2,Screen.height-p.y-s,s,s);
        GUI.DrawTexture(rect,faces[Fallen?4:Mathf.Clamp(Mood,0,3)]);
    }
    private static Texture2D Face(int mood)
    {
        const int n=64;var t=new Texture2D(n,n,TextureFormat.RGBA32,false);
        var pixels=new Color[n*n];var ink=new Color(.18f,.12f,.08f);
        for(int y=0;y<n;y++)for(int x=0;x<n;x++)
        {
            float u=(x-31.5f)/28f,v=(y-31.5f)/28f;
            Color c=u*u+v*v<1?new Color(1,.84f,.25f):Color.clear;
            if(c.a>0)
            {
                bool eye=(Mathf.Abs(u-.34f)<.08f || Mathf.Abs(u+.34f)<.08f) && Mathf.Abs(v-.23f)<.11f;
                bool mouth=mood==0 || mood==3 ? Mathf.Abs(v-(-.48f+.6f*u*u))<.045f && Mathf.Abs(u)<.48f:
                    mood==1?Mathf.Abs(v+.33f)<.045f && Mathf.Abs(u)<.38f:
                    mood==2?Mathf.Abs(v-(-.20f-.7f*u*u))<.05f && Mathf.Abs(u)<.43f:
                    Mathf.Abs(u)<.12f && Mathf.Abs(v+.36f)<.14f;
                if(mood==4)eye=(Mathf.Abs(Mathf.Abs(u)-.34f)<.14f && Mathf.Abs(v-.23f)<.14f &&
                    (Mathf.Abs(v-.23f-(Mathf.Abs(u)-.34f))<.045f || Mathf.Abs(v-.23f+(Mathf.Abs(u)-.34f))<.045f));
                if(eye||mouth)c=ink;
            }
            pixels[y*n+x]=c;
        }
        t.SetPixels(pixels);t.Apply();return t;
    }
    private void OnDestroy(){if(faces!=null)foreach(var face in faces)if(face!=null)Destroy(face);}
}
