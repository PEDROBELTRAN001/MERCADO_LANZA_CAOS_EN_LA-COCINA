#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MarketMissionValidation
{
    private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    private static readonly Stack<IEnumerator> routines=new Stack<IEnumerator>();
    private static readonly List<string> errors=new List<string>();
    private static double deadline;private static int passed;
    public static void Run()
    {
        SessionState.SetBool("MarketMissionValidation",true);Application.runInBackground=true;
        var view=EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView"));view.Show();view.Focus();
        typeof(MarketLifeValidation).GetMethod("ConfigureView",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{view});
        EditorSceneManager.OpenScene("Assets/Scenes/KitchenScene.unity");EditorApplication.EnterPlaymode();
    }
    [InitializeOnLoadMethod]private static void Initialize()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("MarketMissionValidation",false))return;
            errors.Clear();Application.logMessageReceived+=Record;passed=0;deadline=EditorApplication.timeSinceStartup+240;
            routines.Clear();routines.Push(Checks());EditorApplication.update+=Tick;
        };
    }
    private static void Record(string message,string trace,LogType type){if(type==LogType.Error||type==LogType.Exception)errors.Add(message);}
    private static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Validación agotó 240 segundos");
            if(routines.Count==0){Check(errors.Count==0,"Sin errores de ejecución");Finish(0,"PASS: "+passed+" comprobaciones de NPC y misiones");return;}
            var current=routines.Peek();if(!current.MoveNext())routines.Pop();else if(current.Current is IEnumerator next)routines.Push(next);
        }
        catch(Exception error){Finish(1,"FAIL: "+error+"\n"+string.Join("\n",errors));}
    }
    private static void Finish(int code,string result)
    {
        EditorApplication.update-=Tick;Application.logMessageReceived-=Record;SessionState.SetBool("MarketMissionValidation",false);
        Directory.CreateDirectory("Logs");File.WriteAllText("Logs/market-missions-result.txt",result);Debug.Log(result);EditorApplication.Exit(code);
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);passed++;Debug.Log("PASS MISIONES: "+message);}
    private static IEnumerator Wait(float seconds){float end=Time.time+seconds;while(Time.time<end)yield return null;}
    private static IEnumerator RealWait(float seconds){double end=EditorApplication.timeSinceStartup+seconds;while(EditorApplication.timeSinceStartup<end)yield return null;}
    private static IEnumerator Checks()
    {
        double readyBy=EditorApplication.timeSinceStartup+100;
        while((MarketLife.Instance==null || MarketLife.Instance.Pedestrians.Count<108) && EditorApplication.timeSinceStartup<readyBy)yield return null;
        var market=MarketLife.Instance;Check(market!=null && market.Layout!=null,"Navegación disponible");
        Check(market.Pedestrians.Count==108,"108 NPC: triple de la población original");
        var windows=UnityEngine.Object.FindAnyObjectByType<FloatingWindows>();windows.showIntro=false;
        typeof(FloatingWindows).GetMethod("Close",Private).Invoke(windows,null);yield return RealWait(.3f);
        var orders=OrderSystem.Instance;var game=GameManager.Instance;orders.firstOrderDelay=1000;game.gameDuration=5000;game.targetScore=100000;game.requiredVipOrders=999;
        Check(GameFrontEnd.Instance.StartSelectedGame(),"Partida iniciada");SabotageSystem.Instance.sabotageEnabled=false;
        var generate=typeof(OrderSystem).GetMethod("GenerateNewOrder",Private);
        generate.Invoke(orders,null);generate.Invoke(orders,null);generate.Invoke(orders,null);
        yield return Wait(1.5f);
        Check(orders.GetActiveOrders().Count==3,"Tres pedidos simultáneos");
        var colors=new HashSet<Color>();foreach(var order in orders.GetActiveOrders())colors.Add(MarketMissionGuide.ColorFor(order));
        Check(colors.Count==3,"Cada pedido tiene un color distinto");
        Check(UnityEngine.Object.FindObjectsByType<MarketMissionPulse>().Length>0,"Ingredientes y mesas con parpadeo");
        int routePoints=0;foreach(Transform t in orders.GetComponent<MarketMissionGuide>().transform)if(t.name=="Punto de ruta de misión" && t.gameObject.activeSelf)routePoints++;
        Check(routePoints>0,"Rutas de puntos calculadas por los pasillos");
        var first=orders.GetActiveOrders()[0];var customer=first.table.GetComponent<MarketCustomer>();
        Check(customer.Customer!=null && customer.State==MarketCustomer.Visit.Waiting,"Cliente espera en la mesa");
        first.timeRemaining=first.timeLimit*.2f;yield return Wait(.2f);
        Check(customer.Customer.GetComponent<MarketReaction>().Mood==2,"El ánimo cambia al agotarse el tiempo");
        Check(orders.DeliverMostUrgentAutomatically(),"Cascadita entrega el pedido urgente");yield return Wait(.2f);
        Check(customer.State==MarketCustomer.Visit.Eating && first.table.CustomerBusy && !first.table.hasOrder,"Come tras la entrega y reserva la mesa");
        ScreenCapture.CaptureScreenshot("Logs/market-missions-active.png");yield return RealWait(.5f);
        Time.timeScale=3;yield return Wait(4.3f);
        Check(customer.State==MarketCustomer.Visit.Leaving || customer.State==MarketCustomer.Visit.Empty,"Se retira después de comer");
        yield return Wait(9);Time.timeScale=1;
        Check(customer.State==MarketCustomer.Visit.Empty,"Mesa libre después de la salida");
        var second=orders.GetActiveOrders()[0];var hand=market.Worker.Hand;
        foreach(Transform t in hand)UnityEngine.Object.Destroy(t.gameObject);yield return null;
        var dish=new GameObject("Plato de prueba");dish.transform.SetParent(hand,false);dish.AddComponent<DishItem>().recipe=second.recipe;
        yield return Wait(.6f);
        var selected=(Transform)typeof(MarketMissionGuide).GetMethod("NextTarget",Private).Invoke(orders.GetComponent<MarketMissionGuide>(),new object[]{second,market.Worker});
        Check(selected==second.table.transform,"Con el plato terminado la ruta apunta a su mesa");
        second.table.Interact(market.Worker);yield return Wait(.1f);
        Check(!orders.GetActiveOrders().Contains(second) && second.table.GetComponent<MarketCustomer>().State==MarketCustomer.Visit.Eating,"La entrega manual también inicia la comida");
        var third=orders.GetActiveOrders()[0];third.timeRemaining=0;yield return Wait(.2f);
        Check(!third.table.hasOrder && third.table.GetComponent<MarketCustomer>().State!=MarketCustomer.Visit.Waiting,"Pedido vencido libera al cliente");
        var reaction=market.Pedestrians[1].GetComponent<MarketReaction>();reaction.ResetReaction();
        Check(reaction.Fall() && reaction.Fallen,"Caída temporal activada");yield return Wait(2.2f);
        Check(!reaction.Fallen,"El NPC se levanta automáticamente");
        Vector3 original=market.Worker.transform.position;
        Vector3 open=original;bool space=false;
        for(int attempt=0;attempt<200;attempt++)
        {
            if(!market.Layout.TryRandomPoint(out open))continue;space=true;
            foreach(var npc in market.Pedestrians)if((npc.transform.position-open).sqrMagnitude<16f){space=false;break;}
            if(space)break;
        }
        Check(space,"Zona libre para probar contacto físico");
        var actor=market.Pedestrians[1];actor.Agent.ResetPath();
        market.Worker.Teleport(open);market.Worker.usesAI=true;market.Worker.SetAIMovement(Vector3.forward);
        actor.Agent.Warp(open+Vector3.right*4);reaction.ResetReaction();
        var playerReaction=market.Worker.GetComponent<MarketReaction>();if(playerReaction!=null)playerReaction.ResetReaction();
        yield return Wait(.12f);
        actor.Agent.Warp(market.Worker.transform.position+Vector3.forward*.1f);Physics.SyncTransforms();
        yield return Wait(.18f);
        Check(reaction.Fallen && market.Worker.IsStunned,"El contacto físico entre jugador y NPC provoca la caída");
        market.Worker.usesAI=false;market.Worker.SetAIMovement(Vector3.zero);yield return Wait(2.2f);
        Check(!market.Worker.IsStunned,"El jugador recupera el movimiento tras levantarse");
        market.Worker.Teleport(original);actor.ResetForRound();
        GameManager.Instance.SetState(GameManager.GameState.Ready);GameManager.Instance.SetState(GameManager.GameState.Playing);yield return Wait(.3f);
        Check(orders.GetActiveOrders().Count==0 && !customer.Busy,"Reiniciar limpia pedidos y clientes");
        ScreenCapture.CaptureScreenshot("Logs/market-missions-preview.png");yield return RealWait(.5f);
    }
}
#endif
