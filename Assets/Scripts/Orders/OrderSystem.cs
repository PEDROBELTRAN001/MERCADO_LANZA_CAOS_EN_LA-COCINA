using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public class OrderSystem : MonoBehaviour
{
    public static OrderSystem Instance { get; private set; }

    [Header("Order Settings")]
    public float orderInterval = 30f;
    [Tooltip("Tiempo por pedido si la receta no define el suyo")]
    public float orderTimeLimit = 45f;
    [Tooltip("Segundos hasta el primer pedido al empezar la partida")]
    public float firstOrderDelay = 5f;
    [Tooltip("Cantidad máxima de pedidos pendientes al mismo tiempo")]
    public int maxOrders = 3;

    [Header("Dificultad progresiva")]
    [Tooltip("Segundos entre pedidos al final de la partida (al inicio se usa orderInterval)")]
    public float finalOrderInterval = 20f;
    [Tooltip("Multiplicador del tiempo de cada pedido al final de la partida (1 = sin cambio)")]
    public float finalTimeMultiplier = 0.8f;
    [Tooltip("Fraccion de la partida en la que empieza la hora punta (avisa al jugador)")]
    [Range(0f, 1f)] public float rushHourAt = 0.66f;

    [Header("Penalizacion")]
    [Tooltip("Puntos que se pierden cuando un pedido vence (el cliente se va sin comer)")]
    public int expiredPenalty = 10;

    [Header("References")]
    public FoodCourtTable[] tables;

    private List<Order> activeOrders = new List<Order>();
    private RecipeData[] availableRecipes;
    private bool rushAnnounced;
    private int generatedOrders;

    public event System.Action<Order> OnNewOrder;
    public event System.Action<Order> OnOrderCompleted;
    public event System.Action<Order> OnOrderExpired;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void Start()
    {
        availableRecipes = Resources.LoadAll<RecipeData>("Recipes");

        if (availableRecipes.Length == 0)
        {
            Debug.LogWarning("No se encontraron recetas. Crea RecipeData en Resources/Recipes/");
        }

        tables = FindObjectsByType<FoodCourtTable>();
        foreach (var table in tables) if (table.GetComponent<MarketCustomer>() == null) table.gameObject.AddComponent<MarketCustomer>();
        if (GetComponent<MarketMissionGuide>() == null) gameObject.AddComponent<MarketMissionGuide>();

        // El ciclo de pedidos arranca cada vez que empieza (o se reinicia) una partida
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnGameStarted += BeginOrders;
            if (GameManager.Instance.CurrentState == GameManager.GameState.Playing) BeginOrders();
        }
    }

    private void OnDestroy()
    {
        if (GameManager.Instance != null) GameManager.Instance.OnGameStarted -= BeginOrders;
    }

    private void BeginOrders()
    {
        StopAllCoroutines();
        foreach (Order order in activeOrders)
            if (order.table != null) order.table.ClearOrder();
        activeOrders.Clear();
        rushAnnounced = false;
        generatedOrders = 0;
        StartCoroutine(OrderCycle());
    }

    private void Update()
    {
        // Los tiempos de los pedidos bajan cada frame (antes solo bajaban una vez cada orderInterval)
        if (GameManager.Instance != null && GameManager.Instance.CurrentState == GameManager.GameState.Playing)
        {
            UpdateOrders();

            if (!rushAnnounced && Progress >= rushHourAt)
            {
                rushAnnounced = true;
                FloatingWindows.ShowInfo("¡HORA PUNTA!", "Llegan más caseros: los pedidos salen más seguido y con menos tiempo.");
            }
        }
    }

    private IEnumerator OrderCycle()
    {
        yield return new WaitForSeconds(firstOrderDelay);

        while (GameManager.Instance.CurrentState != GameManager.GameState.GameOver &&
               GameManager.Instance.CurrentState != GameManager.GameState.Ready)
        {
            if (PlayerController.GameplayActive && activeOrders.Count < maxOrders)
            {
                GenerateNewOrder();
            }

            yield return new WaitForSeconds(Mathf.Lerp(orderInterval, finalOrderInterval, Progress));
        }
    }

    // 0 al empezar la partida, 1 al terminar
    private float Progress
    {
        get
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.gameDuration <= 0f) return 0f;
            return Mathf.Clamp01(1f - gm.GetTimeRemaining() / gm.gameDuration);
        }
    }

    private void GenerateNewOrder()
    {
        if (!PlayerController.GameplayActive || activeOrders.Count >= maxOrders || availableRecipes.Length == 0) return;

        RecipeData recipe = availableRecipes[Random.Range(0, availableRecipes.Length)];
        // Alterna pedidos VIP desde el primero para ofrecer dos oportunidades temprano.
        bool vip = generatedOrders % 2 == 0;
        if (vip)
        {
            var vipRecipes = System.Array.FindAll(availableRecipes, r => r.vipEligible);
            if (vipRecipes.Length > 0) recipe = vipRecipes[Random.Range(0, vipRecipes.Length)];
            else vip = false;
        }
        // Cada plato tiene su tiempo (un Plato Paceño lleva mas pasos que una ensalada)
        float timeLimit = recipe.timeLimit > 0f ? recipe.timeLimit : orderTimeLimit;
        // Hacia el final de la partida los caseros tienen menos paciencia
        timeLimit *= Mathf.Lerp(1f, finalTimeMultiplier, Progress);
        Order order = new Order(recipe.recipeName, recipe, timeLimit);
        order.isVip = vip;

        FoodCourtTable freeTable = GetFreeTable();
        if (freeTable != null)
        {
            freeTable.SetOrder(order);
            activeOrders.Add(order);
            generatedOrders++;
            OnNewOrder?.Invoke(order);
            Debug.Log("Nuevo pedido: " + order.dishName);
        }
    }

    private void UpdateOrders()
    {
        for (int i = activeOrders.Count - 1; i >= 0; i--)
        {
            if (GameManager.Instance.CurrentState != GameManager.GameState.Playing) break;
            activeOrders[i].timeRemaining -= Time.deltaTime;

            if (activeOrders[i].timeRemaining <= 0)
            {
                Order expired = activeOrders[i];
                string table = expired.table != null ? expired.table.DisplayName : "Una mesa";
                if (expired.table != null) expired.table.ClearOrder();

                // Penalizacion: el cliente se fue sin comer
                GameManager.Instance.AddScore(-expiredPenalty);
                GameManager.Instance.RegisterOrderLost();
                GameHUD.Warn(table + " se fue sin comer (" + expired.dishName + "): -" + expiredPenalty + " puntos");

                OnOrderExpired?.Invoke(expired);
                activeOrders.RemoveAt(i);
                Debug.Log("Pedido expirado!");
            }
        }
    }

    public void CompleteOrder(Order order)
    {
        if (!PlayerController.GameplayActive) return;
        if (activeOrders.Contains(order))
        {
            activeOrders.Remove(order);
            GameManager.Instance.RegisterOrderDelivered();
            if (order.isVip) GameManager.Instance.RegisterVipDelivery(false);
            OnOrderCompleted?.Invoke(order);

            float timeBonus = order.timeRemaining / order.timeLimit;
            int bonusPoints = Mathf.RoundToInt(timeBonus * 25);
            GameManager.Instance.AddScore(bonusPoints);

            Debug.Log("Pedido completado: " + order.dishName + " +Bonus: " + bonusPoints);
        }
    }

    public void RejectContaminatedOrder(Order order)
    {
        if (!PlayerController.GameplayActive || !activeOrders.Remove(order)) return;
        if (order.table != null) order.table.ClearOrder();
        GameManager.Instance.RegisterContaminatedDelivery(order.isVip);
    }

    // Cascadita conserva puntos, reputación, VIP y bonificación de una entrega normal.
    public bool DeliverMostUrgentAutomatically()
    {
        if (!PlayerController.GameplayActive || activeOrders.Count == 0) return false;
        Order selected = activeOrders[0];
        foreach (Order order in activeOrders)
            if (order.timeRemaining < selected.timeRemaining) selected = order;
        if (selected.recipe == null || selected.table == null) return false;
        string dishName = selected.dishName;
        GameManager.Instance.AddScore(selected.recipe.basePoints);
        selected.table.ClearOrder();
        CompleteOrder(selected);
        GameHUD.Notify("¡Cascadita entregó " + dishName + " automáticamente!", 4f);
        return true;
    }

    private FoodCourtTable GetFreeTable()
    {
        foreach (FoodCourtTable table in tables)
        {
            if (!table.hasOrder && !table.CustomerBusy)
            {
                return table;
            }
        }
        return null;
    }

    public List<Order> GetActiveOrders()
    {
        return activeOrders;
    }
}
