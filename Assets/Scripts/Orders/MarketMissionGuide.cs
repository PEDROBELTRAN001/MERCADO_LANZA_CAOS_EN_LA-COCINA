using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Cada comanda conserva un color hasta terminar; puntos calculados sobre el NavMesh.
public class MarketMissionGuide : MonoBehaviour
{
    private static readonly Color[] Palette={new Color(1,.73f,.12f),new Color(.15f,.86f,1),new Color(1,.25f,.7f),new Color(.45f,1,.3f),new Color(.7f,.5f,1)};
    private readonly Dictionary<Order,int> identities=new Dictionary<Order,int>();
    private readonly Dictionary<Order,List<GameObject>> dots=new Dictionary<Order,List<GameObject>>();
    private readonly List<MarketMissionPulse> pulsing=new List<MarketMissionPulse>();
    private IngredientCrate[] crates;
    private Interactable[] stations;
    private float refresh;
    private Material material;
    private Mesh sphere;
    public static Color ColorFor(Order order)
    {
        var guide=OrderSystem.Instance!=null?OrderSystem.Instance.GetComponent<MarketMissionGuide>():null;
        if(order==null || guide==null)return Palette[0];
        if(!guide.identities.TryGetValue(order,out int id))
        {
            // Reutilizar sólo colores de comandas que ya finalizaron.
            id=0;while(id<Palette.Length-1 && guide.identities.ContainsValue(id))id++;
            guide.identities[order]=id;
        }
        return Palette[id];
    }
    private void Start()
    {
        crates=FindObjectsByType<IngredientCrate>();stations=FindObjectsByType<Interactable>();
        material=MarketDrawing.Material(Color.white);material.enableInstancing=true;
        var prototype=GameObject.CreatePrimitive(PrimitiveType.Sphere);sphere=prototype.GetComponent<MeshFilter>().sharedMesh;Destroy(prototype);
    }
    private void Update()
    {
        bool active=PlayerController.GameplayActive;
        foreach(var list in dots.Values)foreach(var dot in list)if(dot!=null)dot.SetActive(active);
        if(!active)return;
        refresh-=Time.deltaTime;if(refresh>0)return;refresh=.45f;
        foreach(var pulse in pulsing)if(pulse!=null)pulse.enabled=false;pulsing.Clear();
        var orders=OrderSystem.Instance.GetActiveOrders();
        var stale=new List<Order>();foreach(var order in dots.Keys)if(!orders.Contains(order))stale.Add(order);
        foreach(var order in stale){foreach(var dot in dots[order])Destroy(dot);dots.Remove(order);identities.Remove(order);}
        var worker=LocalMultiplayer.Instance!=null?LocalMultiplayer.Instance.Worker:null;
        var nav=InvestigationSystem.Instance!=null?InvestigationSystem.Instance.Navigation:null;
        if(worker==null || nav==null || !nav.Ready)return;
        foreach(var order in orders)
        {
            Color color=ColorFor(order);
            if(order.table!=null)Pulse(order.table,color);
            if(order.recipe==null)continue;
            bool delivering=worker.HeldItem!=null && worker.HeldItem.TryGetComponent(out DishItem held) && held.recipe==order.recipe;
            if(!delivering)foreach(var crate in crates)
                if(crate!=null && System.Array.IndexOf(order.recipe.requiredIngredients,crate.ingredientType)>=0 &&
                    (AssemblyStation.Instance==null || !AssemblyStation.Instance.IsOnPlate(order.recipe,crate.ingredientType)))Pulse(crate,color);
            Transform next=NextTarget(order,worker);
            var body=worker.GetComponent<Collider>();
            Vector3 feet=worker.transform.position;if(body!=null)feet.y=body.bounds.min.y;
            DrawRoute(order,feet,next,color,nav);
        }
    }
    private Transform NextTarget(Order order,PlayerController worker)
    {
        var item=worker.HeldItem;
        if(item!=null && item.TryGetComponent(out DishItem dish))return dish.recipe==order.recipe?order.table.transform:null;
        if(item!=null && item.TryGetComponent(out Ingredient ingredient))
        {
            var prep=order.recipe.PrepOf(ingredient.ingredientType);
            foreach(var station in stations)
                if(station!=null && !RecipeData.IsPrepared(ingredient,prep) &&
                    (prep==RecipeData.Prep.Cook && station is CookingStation || prep==RecipeData.Prep.Chop && station is ChoppingStation))return station.transform;
            return AssemblyStation.Instance!=null?AssemblyStation.Instance.transform:null;
        }
        if(item!=null && item.GetComponent<Plate>()!=null)return AssemblyStation.Instance!=null?AssemblyStation.Instance.transform:null;
        var assembly=AssemblyStation.Instance;
        if(assembly!=null && assembly.HasReadyDish())return assembly.transform;
        if(assembly!=null && !assembly.HasPlate())
            foreach(var station in stations)if(station is WashingStation)return station.transform;
        foreach(var type in order.recipe.requiredIngredients)
        {
            if(assembly!=null && assembly.IsOnPlate(order.recipe,type))continue;
            IngredientCrate nearest=null;float distance=float.MaxValue;
            foreach(var crate in crates)if(crate!=null && crate.ingredientType==type)
            {float d=(crate.transform.position-worker.transform.position).sqrMagnitude;if(d<distance){distance=d;nearest=crate;}}
            if(nearest!=null)return nearest.transform;
        }
        return assembly!=null?assembly.transform:order.table.transform;
    }
    private void Pulse(Interactable target,Color color)
    {
        if(target==null)return;
        var pulse=target.GetComponent<MarketMissionPulse>()??target.gameObject.AddComponent<MarketMissionPulse>();
        if(pulsing.Contains(pulse))return;
        pulse.Tint=color;pulse.enabled=true;pulsing.Add(pulse);
    }
    private void DrawRoute(Order order,Vector3 start,Transform target,Color color,MarketNavigation nav)
    {
        if(!dots.TryGetValue(order,out var list)){list=new List<GameObject>();dots[order]=list;}
        foreach(var dot in list)dot.SetActive(false);
        if(!TryInteractionPath(nav,start,target,out var path))return;
        int used=0;float carry=identities[order]*.2f;
        for(int i=1;i<path.corners.Length && used<180;i++)
        {
            Vector3 a=path.corners[i-1],b=path.corners[i];float length=Vector3.Distance(a,b);
            for(float d=carry;d<length && used<180;d+=.8f)
            {
                GameObject dot;
                if(used==list.Count)
                {
                    dot=new GameObject("Punto de ruta de misión");dot.transform.SetParent(transform,false);
                    dot.AddComponent<MeshFilter>().sharedMesh=sphere;
                    dot.AddComponent<MeshRenderer>().sharedMaterial=material;list.Add(dot);
                }
                else dot=list[used];
                dot.SetActive(true);dot.transform.position=Vector3.Lerp(a,b,d/Mathf.Max(.001f,length))+Vector3.up*.09f;
                dot.transform.localScale=new Vector3(.19f,.045f,.19f);
                var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);block.SetColor("_Color",color);dot.GetComponent<Renderer>().SetPropertyBlock(block);used++;
            }
            carry=Mathf.Repeat(carry-length,.8f);
        }
        Pulse(target.GetComponent<Interactable>(),color);
    }
    public static bool TryInteractionPath(MarketNavigation nav,Vector3 start,Transform target,out NavMeshPath path)
    {
        path=new NavMeshPath();
        if(target==null || !nav.Sample(start,1.2f,out start))return false;
        var body=target.GetComponent<Collider>();var b=body!=null?body.bounds:new Bounds(target.position,Vector3.one);
        Vector3 toward=Vector3.ProjectOnPlane(start-b.center,Vector3.up).normalized;if(toward.sqrMagnitude<.01f)toward=Vector3.forward;
        var filter=new NavMeshQueryFilter{agentTypeID=nav.AgentType,areaMask=NavMesh.AllAreas};
        // Buscar junto al mueble y a nivel del suelo: su centro puede caer en una isla
        // de NavMesh sobre la encimera, que no es accesible para el jugador.
        for(int ring=0;ring<3;ring++)for(int i=0;i<8;i++)
        {
            float angle=i==0?0:((i+1)/2)*45f*(i%2==0?-1:1);
            Vector3 direction=Quaternion.Euler(0,angle,0)*toward;
            Vector3 candidate=b.center+direction*(Mathf.Max(b.extents.x,b.extents.z)+.55f+ring*.65f);candidate.y=b.min.y;
            if(nav.Sample(candidate,.9f,out var goal) && NavMesh.CalculatePath(start,goal,filter,path) && path.status==NavMeshPathStatus.PathComplete)return true;
        }
        return false;
    }
    private void OnDisable(){foreach(var p in pulsing)if(p!=null)p.enabled=false;foreach(var list in dots.Values)foreach(var dot in list)if(dot!=null)dot.SetActive(false);}
    private void OnGUI()
    {
        if(!PlayerController.GameplayActive || LocalMultiplayer.Instance==null || LocalMultiplayer.Instance.Worker==null)return;
        var worker=LocalMultiplayer.Instance.Worker;var camera=worker.viewCamera!=null?worker.viewCamera:Camera.main;if(camera==null)return;
        var style=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold,fontSize=14};style.normal.textColor=new Color(.05f,.09f,.07f);
        foreach(var order in OrderSystem.Instance.GetActiveOrders())if(order.table!=null)
        {
            Vector3 p=camera.WorldToScreenPoint(order.table.transform.position+Vector3.up*3.4f);
            if(p.z<=0 || !camera.pixelRect.Contains(new Vector2(p.x,p.y)))continue;
            var rect=new Rect(p.x-100,Screen.height-p.y-25,200,25);
            MarketDrawing.Fill(rect,ColorFor(order));GUI.Label(rect,"ENTREGAR · "+order.table.DisplayName,style);
        }
    }
    private void OnDestroy(){if(material!=null)Destroy(material);}
}

public class MarketMissionPulse : MonoBehaviour
{
    public Color Tint;
    private Renderer[] renderers;
    private MaterialPropertyBlock[] original;
    private MaterialPropertyBlock block;
    private void Awake()
    {
        renderers=GetComponentsInChildren<Renderer>();original=new MaterialPropertyBlock[renderers.Length];block=new MaterialPropertyBlock();
        for(int i=0;i<renderers.Length;i++){original[i]=new MaterialPropertyBlock();renderers[i].GetPropertyBlock(original[i]);}
    }
    private void Update()
    {
        if(!PlayerController.GameplayActive){Restore();return;}
        float pulse=Mathf.Pow(.5f+.5f*Mathf.Sin(Time.time*6),2)*.65f;
        for(int i=0;i<renderers.Length;i++)if(renderers[i]!=null && renderers[i].sharedMaterial!=null)
        {
            renderers[i].GetPropertyBlock(block);
            Color basis=original[i].HasColor("_BaseColor")?original[i].GetColor("_BaseColor"):renderers[i].sharedMaterial.color;
            Color color=Color.Lerp(basis,Tint,pulse);block.SetColor("_BaseColor",color);block.SetColor("_Color",color);renderers[i].SetPropertyBlock(block);
        }
    }
    private void Restore(){if(renderers==null)return;for(int i=0;i<renderers.Length;i++)if(renderers[i]!=null)renderers[i].SetPropertyBlock(original[i]);}
    private void OnDisable(){Restore();}
}
