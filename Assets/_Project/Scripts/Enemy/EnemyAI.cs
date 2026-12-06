using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 敵の状態。
/// </summary>
public enum EnemyState
{
    /// <summary>巡回地点を順に回る</summary>
    Patrol,
    /// <summary>プレイヤーを追いかける</summary>
    Chase,
    /// <summary>見失ったプレイヤーを最後に見た場所へ探しに行く</summary>
    Search,
    /// <summary>攻撃の予備動作（止まって待つ）</summary>
    Windup,
    /// <summary>攻撃後の間隔（止まって待つ）</summary>
    Cooldown,
}

/// <summary>
/// 敵の巡回・発見・追跡・攻撃を行う（NavMeshAgent を使用）。
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyAI : MonoBehaviour
{
    // プレイヤーを探し直す間隔（秒）
    private const float TargetSearchInterval = 0.2f;
    // 目的地に着いたとみなす余裕（m）
    private const float ArriveTolerance = 0.1f;
    // 巡回・探索で目的地に着いたとみなす距離（m）
    private const float PatrolStoppingDistance = 0.2f;
    // 攻撃距離に対して、追跡中に止まり始める距離の割合
    private const float ChaseStoppingRatio = 0.8f;
    // 予備動作・攻撃間隔中に相手の方を向く速さ（度/秒）
    private const float FacingTurnSpeed = 360f;
    private const string PlayerTag = "Player";

    [Header("巡回")]
    [Tooltip("巡回地点（2つ以上）。順番に回り、最後まで行ったら最初に戻る")]
    [SerializeField] private Transform[] _patrolPoints;
    [Tooltip("巡回中の歩く速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _patrolSpeed = 2.5f;

    [Header("追跡")]
    [Tooltip("追跡中・探索中の速さ（m/秒）")]
    [SerializeField, Min(0f)] private float _chaseSpeed = 4.5f;
    [Tooltip("見えない状態がこの秒数続くと、最後に見た場所へ探しに行く")]
    [SerializeField, Min(0f)] private float _loseSightTime = 3f;

    [Header("発見")]
    [Tooltip("見える距離（m）")]
    [SerializeField, Min(0f)] private float _viewDistance = 12f;
    [Tooltip("見える角度（度、正面を中心にした全体の角度）")]
    [SerializeField, Range(0f, 360f)] private float _viewAngle = 90f;
    [Tooltip("視線を出す高さ（足元からの m）")]
    [SerializeField, Min(0f)] private float _eyeHeight = 1.2f;
    [Tooltip("プレイヤーのどの高さを見るか（プレイヤーの足元からの m）")]
    [SerializeField, Min(0f)] private float _targetHeight = 1.0f;
    [Tooltip("視線を遮るレイヤー")]
    [SerializeField] private LayerMask _sightBlockMask = ~0;

    [Header("攻撃")]
    [Tooltip("攻撃する距離（水平の m）")]
    [SerializeField, Min(0f)] private float _attackRange = 1.8f;
    [Tooltip("攻撃の予備動作の長さ（秒）")]
    [SerializeField, Min(0f)] private float _windupTime = 0.6f;
    [Tooltip("攻撃してから次の攻撃までの間隔（秒）")]
    [SerializeField, Min(0f)] private float _attackCooldown = 1.5f;
    [Tooltip("1回の攻撃で与えるダメージ量")]
    [SerializeField, Min(0)] private int _damage = 20;

    private NavMeshAgent _agent;
    private int _patrolIndex;
    private Transform _target;
    private Transform _visibleTarget;
    private Vector3 _lastSeenPosition;
    private float _lostTimer;
    private float _stateTimer;
    private float _searchTimer;
    private float _stunTimer;
    private bool _hasWarnedPatrolPoints;
    private bool _hasWarnedNavMesh;

    /// <summary>今の状態。</summary>
    public EnemyState CurrentState { get; private set; } = EnemyState.Patrol;

    /// <summary>外から動きを止められているか。</summary>
    public bool IsStunned => _stunTimer > 0f;

    private void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
    }

    private void Start()
    {
        ChangeState(EnemyState.Patrol);
    }

    private void Update()
    {
        if (!_agent.isOnNavMesh)
        {
            if (!_hasWarnedNavMesh)
            {
                Debug.LogWarning($"{name}: NavMesh の上にいないため動けません。NavMesh を Bake してください。", this);
                _hasWarnedNavMesh = true;
            }
            return;
        }

        // 止められている間は何もしない。解けたら今の状態をやり直す
        if (IsStunned)
        {
            _stunTimer -= Time.deltaTime;
            if (_stunTimer <= 0f)
            {
                _stunTimer = 0f;
                ChangeState(CurrentState);
            }
            return;
        }

        // 見えているプレイヤーを一定間隔で探し直す
        _searchTimer -= Time.deltaTime;
        if (_searchTimer <= 0f)
        {
            _searchTimer = TargetSearchInterval;
            _visibleTarget = FindVisibleTarget();
        }

        if (_visibleTarget != null)
        {
            _target = _visibleTarget;
            _lastSeenPosition = _target.position;
        }

        switch (CurrentState)
        {
            case EnemyState.Patrol:
                UpdatePatrol();
                break;
            case EnemyState.Chase:
                UpdateChase();
                break;
            case EnemyState.Search:
                UpdateSearch();
                break;
            case EnemyState.Windup:
                UpdateWindup();
                break;
            case EnemyState.Cooldown:
                UpdateCooldown();
                break;
        }
    }

    /// <summary>
    /// 指定した秒数だけ動き・発見・攻撃を止める（声の能力などから呼ぶ）。
    /// 止まっている間にまた呼ばれたら、残り時間の長い方を使う。
    /// </summary>
    /// <param name="duration">止める秒数</param>
    public void Stun(float duration)
    {
        if (duration <= 0f)
        {
            return;
        }

        // 予備動作・攻撃間隔中なら攻撃を取り消し、解けたら追跡からやり直す
        if (CurrentState == EnemyState.Windup || CurrentState == EnemyState.Cooldown)
        {
            CurrentState = EnemyState.Chase;
        }

        _stunTimer = Mathf.Max(_stunTimer, duration);
        StopAgent();
    }

    private void UpdatePatrol()
    {
        if (_visibleTarget != null)
        {
            ChangeState(EnemyState.Chase);
            return;
        }

        if (!HasEnoughPatrolPoints())
        {
            return;
        }

        if (HasArrived())
        {
            _patrolIndex = (_patrolIndex + 1) % _patrolPoints.Length;
            SetDestination(_patrolPoints[_patrolIndex].position);
        }
    }

    private void UpdateChase()
    {
        if (_target == null)
        {
            ChangeState(EnemyState.Patrol);
            return;
        }

        if (_visibleTarget != null)
        {
            _lostTimer = 0f;
            SetDestination(_target.position);

            if (GetHorizontalDistance(_target.position) <= _attackRange)
            {
                ChangeState(EnemyState.Windup);
            }
            return;
        }

        // 見えない間は最後に見た場所へ向かいながら時間を数える
        _lostTimer += Time.deltaTime;
        SetDestination(_lastSeenPosition);
        if (_lostTimer >= _loseSightTime)
        {
            ChangeState(EnemyState.Search);
        }
    }

    private void UpdateSearch()
    {
        if (_visibleTarget != null)
        {
            ChangeState(EnemyState.Chase);
            return;
        }

        if (HasArrived())
        {
            _target = null;
            _patrolIndex = FindNearestPatrolIndex();
            ChangeState(EnemyState.Patrol);
        }
    }

    private void UpdateWindup()
    {
        if (_target == null)
        {
            ChangeState(EnemyState.Patrol);
            return;
        }

        FaceTowards(_target.position);
        _stateTimer -= Time.deltaTime;
        if (_stateTimer <= 0f)
        {
            PerformAttack();
            ChangeState(EnemyState.Cooldown);
        }
    }

    private void UpdateCooldown()
    {
        if (_target != null)
        {
            FaceTowards(_target.position);
        }

        _stateTimer -= Time.deltaTime;
        if (_stateTimer <= 0f)
        {
            ChangeState(EnemyState.Chase);
        }
    }

    /// <summary>
    /// Player タグのオブジェクトのうち、見えている中で一番近いものを返す（いなければ null）。
    /// </summary>
    private Transform FindVisibleTarget()
    {
        GameObject[] players = GameObject.FindGameObjectsWithTag(PlayerTag);
        Transform nearest = null;
        float nearestDistance = float.MaxValue;

        foreach (GameObject player in players)
        {
            Transform candidate = player.transform;
            if (!CanSee(candidate))
            {
                continue;
            }

            float distance = Vector3.Distance(transform.position, candidate.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = candidate;
            }
        }

        return nearest;
    }

    /// <summary>
    /// 距離・正面からの角度・壁による遮りを調べ、相手が見えるかを返す。
    /// </summary>
    private bool CanSee(Transform target)
    {
        Vector3 eye = transform.position + Vector3.up * _eyeHeight;
        Vector3 targetPoint = target.position + Vector3.up * _targetHeight;
        Vector3 toTarget = targetPoint - eye;
        float distance = toTarget.magnitude;

        if (distance > _viewDistance)
        {
            return false;
        }

        Vector3 flatForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        Vector3 flatToTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
        if (flatToTarget.sqrMagnitude > 0.0001f && Vector3.Angle(flatForward, flatToTarget) > _viewAngle * 0.5f)
        {
            return false;
        }

        // 間に何かあれば、それが相手自身（またはその子）のときだけ見えている
        if (Physics.Raycast(eye, toTarget / Mathf.Max(distance, 0.0001f), out RaycastHit hit, distance, _sightBlockMask, QueryTriggerInteraction.Ignore))
        {
            return hit.transform == target || hit.transform.IsChildOf(target);
        }

        return true;
    }

    /// <summary>
    /// 予備動作のあとの攻撃。まだ届く距離にいれば当たりとしてダメージを与える。
    /// </summary>
    private void PerformAttack()
    {
        if (_target == null || GetHorizontalDistance(_target.position) > _attackRange)
        {
            Debug.Log($"{name} の攻撃は外れた");
            return;
        }

        Debug.Log($"{name} の攻撃が {_target.name} に当たった（ダメージ {_damage}）");

        IDamageable damageable = _target.GetComponentInParent<IDamageable>();
        if (damageable != null)
        {
            damageable.TakeDamage(_damage);
        }
    }

    /// <summary>
    /// 状態を切り替え、その状態に合わせて NavMeshAgent を設定する（同じ状態を指定するとやり直す）。
    /// </summary>
    private void ChangeState(EnemyState next)
    {
        CurrentState = next;

        switch (next)
        {
            case EnemyState.Patrol:
                ResumeAgent(_patrolSpeed, PatrolStoppingDistance);
                if (HasEnoughPatrolPoints())
                {
                    SetDestination(_patrolPoints[_patrolIndex].position);
                }
                else
                {
                    StopAgent();
                }
                break;
            case EnemyState.Chase:
                _lostTimer = 0f;
                ResumeAgent(_chaseSpeed, _attackRange * ChaseStoppingRatio);
                break;
            case EnemyState.Search:
                ResumeAgent(_chaseSpeed, PatrolStoppingDistance);
                SetDestination(_lastSeenPosition);
                break;
            case EnemyState.Windup:
                _stateTimer = _windupTime;
                StopAgent();
                break;
            case EnemyState.Cooldown:
                _stateTimer = _attackCooldown;
                StopAgent();
                break;
        }
    }

    private void SetAgentSpeed(float speed)
    {
        _agent.speed = speed;
    }

    private void ResumeAgent(float speed, float stoppingDistance)
    {
        SetAgentSpeed(speed);
        _agent.stoppingDistance = stoppingDistance;
        _agent.isStopped = false;
    }

    private void StopAgent()
    {
        if (_agent.isOnNavMesh)
        {
            _agent.isStopped = true;
        }
        _agent.velocity = Vector3.zero;
    }

    private void SetDestination(Vector3 position)
    {
        if (_agent.isOnNavMesh)
        {
            _agent.SetDestination(position);
        }
    }

    private bool HasArrived()
    {
        return !_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + ArriveTolerance;
    }

    private bool HasEnoughPatrolPoints()
    {
        bool hasEnough = _patrolPoints != null && _patrolPoints.Length >= 2;
        if (hasEnough)
        {
            foreach (Transform point in _patrolPoints)
            {
                if (point == null)
                {
                    hasEnough = false;
                    break;
                }
            }
        }

        if (!hasEnough && !_hasWarnedPatrolPoints)
        {
            Debug.LogWarning($"{name}: 巡回地点が2つ未満（または空の欄がある）ため、その場で待機します。", this);
            _hasWarnedPatrolPoints = true;
        }

        return hasEnough;
    }

    /// <summary>
    /// 今の位置から一番近い巡回地点の番号を返す（巡回地点が足りなければ 0）。
    /// </summary>
    private int FindNearestPatrolIndex()
    {
        if (!HasEnoughPatrolPoints())
        {
            return 0;
        }

        int nearestIndex = 0;
        float nearestDistance = float.MaxValue;
        for (int i = 0; i < _patrolPoints.Length; i++)
        {
            float distance = Vector3.Distance(transform.position, _patrolPoints[i].position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestIndex = i;
            }
        }

        return nearestIndex;
    }

    private float GetHorizontalDistance(Vector3 position)
    {
        Vector3 offset = position - transform.position;
        offset.y = 0f;
        return offset.magnitude;
    }

    private void FaceTowards(Vector3 position)
    {
        Vector3 direction = position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Quaternion targetRotation = Quaternion.LookRotation(direction);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, FacingTurnSpeed * Time.deltaTime);
    }

    [ContextMenu("確認用: 3秒止める")]
    private void DebugStunThreeSeconds()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("「確認用: 3秒止める」は Play 中のみ使えます。");
            return;
        }

        Stun(3f);
        Debug.Log($"{name} を3秒止めた");
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 eye = transform.position + Vector3.up * _eyeHeight;

        // 見える距離と角度
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(eye, _viewDistance);
        Vector3 leftEdge = Quaternion.Euler(0f, -_viewAngle * 0.5f, 0f) * transform.forward;
        Vector3 rightEdge = Quaternion.Euler(0f, _viewAngle * 0.5f, 0f) * transform.forward;
        Gizmos.DrawLine(eye, eye + leftEdge * _viewDistance);
        Gizmos.DrawLine(eye, eye + rightEdge * _viewDistance);

        // 攻撃距離
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, _attackRange);
    }
}
