using UnityEngine;

// Una mesa permanece reservada mientras el cliente come y se retira.
public class MarketCustomer : MonoBehaviour
{
    public enum Visit { Empty, Waiting, Eating, Leaving }
    public Visit State { get; private set; }
    public bool Busy => State != Visit.Empty;
    public MarketPedestrian Customer { get; private set; }
    private FoodCourtTable table;
    private Order observed;
    private float timer;
    private GameObject decoration, meal;
    private OrderSystem orders;
    private Vector3 standing;
    private static int customerSequence;
    private Quaternion customerRest;
    private void Start()
    {
        table=GetComponent<FoodCourtTable>();orders=OrderSystem.Instance;
        if(orders!=null)orders.OnOrderCompleted+=Delivered;
        if(GameManager.Instance!=null)GameManager.Instance.OnGameStarted+=ResetVisit;
        Decorate();
    }
    private void Decorate()
    {
        var body=table.GetComponent<Collider>();var b=body!=null?body.bounds:new Bounds(transform.position,Vector3.one);
        decoration=new GameObject("Mantel y entrega de la mesa");
        decoration.transform.position=new Vector3(b.center.x,b.max.y+.025f,b.center.z);
        var cloth=GameObject.CreatePrimitive(PrimitiveType.Cube);Destroy(cloth.GetComponent<Collider>());
        cloth.name="Mantel de aguayo";cloth.transform.SetParent(decoration.transform,false);
        cloth.transform.localScale=new Vector3(Mathf.Max(.7f,b.size.x*.84f),.025f,Mathf.Max(.6f,b.size.z*.84f));
        cloth.GetComponent<Renderer>().sharedMaterial=MarketDrawing.Material(new Color(.97f,.94f,.86f));
        for(int i=0;i<5;i++)
        {
            var stripe=GameObject.CreatePrimitive(PrimitiveType.Cube);Destroy(stripe.GetComponent<Collider>());
            stripe.transform.SetParent(decoration.transform,false);
            stripe.transform.localPosition=new Vector3(0,.02f,(i-2)*.045f);
            stripe.transform.localScale=new Vector3(cloth.transform.localScale.x,.012f,.035f);
            stripe.GetComponent<Renderer>().sharedMaterial=MarketDrawing.Material(new[]{AndeanUI.Magenta,AndeanUI.Yellow,AndeanUI.Red,AndeanUI.Green,AndeanUI.Blue}[i]);
        }
    }
    private void Update()
    {
        if(!PlayerController.GameplayActive || table==null)return;
        var order=table.GetCurrentOrder();
        if(State==Visit.Empty && order!=null)Spawn(order);
        if(Customer==null)return;
        var reaction=Customer.GetComponent<MarketReaction>();
        if(State==Visit.Waiting)
        {
            if(order==null){Leave(false);return;}
            float patience=order.timeRemaining/Mathf.Max(1,order.timeLimit);
            reaction.Mood=patience>.6f?0:patience>.3f?1:2;
            if(!reaction.Fallen)Customer.transform.rotation=Quaternion.Slerp(Customer.transform.rotation,
                Quaternion.LookRotation(Vector3.ProjectOnPlane(table.transform.position-Customer.transform.position,Vector3.up)),Time.deltaTime*3);
        }
        else if(State==Visit.Eating)
        {
            timer-=Time.deltaTime;reaction.Mood=3;
            if(meal!=null)meal.transform.localScale=Vector3.one*Mathf.Lerp(.25f,1,Mathf.Clamp01(timer/4f));
            if(timer<=0)Leave(true);
        }
        else if(State==Visit.Leaving)
        {
            timer-=Time.deltaTime;
            if(timer<=0 || (Customer.Agent.isOnNavMesh && !Customer.Agent.pathPending && Customer.Agent.remainingDistance<.4f))ResetVisit();
        }
    }
    private void Spawn(Order order)
    {
        var market=MarketLife.Instance;var nav=InvestigationSystem.Instance!=null?InvestigationSystem.Instance.Navigation:null;
        if(market==null || market.Layout==null || nav==null || !nav.Ready)return;
        var body=table.GetComponent<Collider>();Bounds b=body!=null?body.bounds:new Bounds(transform.position,Vector3.one);
        Vector3 start=market.Worker.transform.position;var playerBody=market.Worker.GetComponent<Collider>();if(playerBody!=null)start.y=playerBody.bounds.min.y;
        if(!MarketMissionGuide.TryInteractionPath(nav,start,table.transform,out var path) || path.corners.Length==0)return;
        standing=path.corners[path.corners.Length-1];
        var root=new GameObject("Cliente esperando en "+table.name);root.transform.position=standing;
        Customer=root.AddComponent<MarketPedestrian>();
        // Alternar los dos modelos humanos sin los índices reservados a mascotas.
        Customer.Initialize(market,nav,customerSequence++%2);
        customerRest=Customer.transform.childCount>0?Customer.transform.GetChild(0).localRotation:Quaternion.identity;
        Customer.CustomerControlled=true;
        Customer.Agent.ResetPath();Customer.GetComponent<MarketReaction>().AlwaysShow=true;
        observed=order;State=Visit.Waiting;
    }
    private void Delivered(Order order)
    {
        if(order.table!=table)return;
        if(Customer==null)Spawn(order);
        if(Customer==null)return;
        observed=order;State=Visit.Eating;timer=4f;
        if(order.recipe!=null && order.recipe.dishPrefab!=null)
        {
            meal=new GameObject("Bocado del cliente");
            var visual=Instantiate(order.recipe.dishPrefab,meal.transform);
            var renderers=visual.GetComponentsInChildren<Renderer>();
            if(renderers.Length>0)
            {
                Bounds b=renderers[0].bounds;foreach(var r in renderers)b.Encapsulate(r.bounds);
                visual.transform.localScale*=.45f/Mathf.Max(.01f,Mathf.Max(b.size.x,b.size.z));
                b=renderers[0].bounds;foreach(var r in renderers)b.Encapsulate(r.bounds);
                visual.transform.position-=b.center;
            }
            meal.transform.position=standing+Customer.transform.forward*.4f+Vector3.up*1.1f;
            foreach(var c in meal.GetComponentsInChildren<Collider>())c.enabled=false;
        }
    }
    private void LateUpdate()
    {
        if(State!=Visit.Eating || Customer==null || !PlayerController.GameplayActive)return;
        // Gesto de comer: inclinación pequeña, sin alterar el collider de navegación.
        if(Customer.GetComponent<MarketReaction>().Fallen)return;
        if(Customer.transform.childCount>0)
            Customer.transform.GetChild(0).localRotation=customerRest*Quaternion.Euler(5f+Mathf.Sin(Time.time*5)*5f,0,0);
        if(meal!=null)meal.transform.position=standing+Customer.transform.forward*.4f+Vector3.up*(1.1f+Mathf.Sin(Time.time*5)*.04f);
    }
    private void Leave(bool happy)
    {
        State=Visit.Leaving;timer=8;
        if(Customer.transform.childCount>0)Customer.transform.GetChild(0).localRotation=customerRest;
        if(meal!=null)Destroy(meal);
        Customer.GetComponent<MarketReaction>().Mood=happy?3:2;
        var market=MarketLife.Instance;
        for(int i=0;i<24;i++)if(market.Layout.TryRandomPoint(out var point) && Vector3.Distance(point,standing)>5 &&
            InvestigationSystem.Instance.Navigation.CanReach(standing,point,out point))
        { Customer.Agent.SetDestination(point);return; }
        timer=2;
    }
    private void ResetVisit()
    {
        if(Customer!=null)Destroy(Customer.gameObject);
        if(meal!=null)Destroy(meal);
        Customer=null;observed=null;State=Visit.Empty;
    }
    private void OnDestroy()
    {
        if(orders!=null)orders.OnOrderCompleted-=Delivered;
        if(GameManager.Instance!=null)GameManager.Instance.OnGameStarted-=ResetVisit;
        ResetVisit();
        if(decoration!=null)
        {
            foreach(var r in decoration.GetComponentsInChildren<Renderer>())Destroy(r.sharedMaterial);
            Destroy(decoration);
        }
    }
}
