# SolidarityGrid

Red de procesadores de pagos distribuida, pensada para entornos donde no se puede depender de un único líder.

---

## Requisitos previos

Antes de levantar el clúster necesitas:

1. **Docker Desktop** instalado y **en ejecución**. Sin eso, `docker compose` no puede crear contenedores.
2. Opcional: Postman o `curl` para probar `POST /pay`.


---

## Cómo levantarlo

Un solo comando, desde la raíz del repositorio:

```bash
docker compose up --build
```

Eso levanta:

| Servicio   | Rol                                      |
|------------|------------------------------------------|
| `postgres` | Persistencia y coordinación              |
| `migrate`  | Aplica migraciones EF Core y termina     |
| `node1`–`3`| Tres APIs .NET idénticas                 |
| `nginx`    | Entrada única + balanceo round-robin     |

Entrada HTTP:

```text
http://localhost:8080/pay
```

Nodos directos (opcional): `5001`, `5002`, `5003`.

Para apagar todo:

```bash
docker compose down
```

---

## Arquitectura

No hay nodo líder. Los tres contenedores corren la misma imagen; cualquiera puede recibir un pago y cualquiera puede recuperarlo.

```mermaid
flowchart TB
    Client[Cliente / Postman]
    Nginx[Nginx - Round Robin]
    N1[Node1]
    N2[Node2]
    N3[Node3]
    PG[(PostgreSQL)]

    Client -->|POST /pay| Nginx
    Nginx --> N1
    Nginx --> N2
    Nginx --> N3

    N1 <-->|HTTP /heartbeat| N2
    N1 <-->|HTTP /heartbeat| N3
    N2 <-->|HTTP /heartbeat| N3

    N1 --> PG
    N2 --> PG
    N3 --> PG
```

### Separación de responsabilidades

La detección de fallos y la coordinación no viven en el mismo mecanismo:

- **Heartbeat HTTP** → “este compañero dejó de responder”.
- **PostgreSQL (UPDATE condicional)** → “quién se queda con la transacción huérfana”.

Esa decisión mantiene el diseño simple: la malla solo observa salud; la base de datos resuelve la carrera entre recuperadores.

Nginx además reintenta el `POST /pay` si el upstream muere a mitad de request (`503` / error de conexión). Eso es seguro porque el endpoint es idempotente por `ExternalTransactionId`.

---

## Stack y por qué

| Tecnología | Motivo |
|------------|--------|
| **.NET 8** | Buen soporte. |
| **ASP.NET Core Web API** | Misma app sirve pagos y heartbeats. |
| **PostgreSQL + EF Core** | Persistencia y “candado” distribuido vía SQL atómico. |
| **Docker Compose** | Clúster reproducible con un comando. |
| **Nginx** | Balanceo round-robin sin meter lógica de routing en los nodos. |
| **HTTP mesh** | Comunicación P2P directa, sin cola externa. |
| **ILogger** | La historia del failover se lee en los logs. |

Se descartó un broker externo porque el enunciado lo prohíbe y, para esta PoC, añadiría un SPOF y complejidad que no aportan al problema central: **ayuda mutua entre nodos**.

---

## Estructura del código (Clean Architecture)

```text
src/
  SolidarityGrid.Api/             # Host HTTP, controllers, Docker entrypoint
  SolidarityGrid.Application/     # Casos de uso, contratos, orquestación
  SolidarityGrid.Domain/          # Transaction, estados, reglas de dominio
  SolidarityGrid.Infrastructure/  # EF Core, repos, heartbeats, recovery
```

- **Api** — `PaymentsController`, `HeartbeatController`, wiring del host.
- **Application** — `PaymentService` / `PaymentProcessor` e interfaces (`ITransactionRepository`, etc.).
- **Domain** — entidad `Transaction` y transiciones de estado (`Pending` → `Processing` → `Completed`).
- **Infrastructure** — `AppDbContext`, repositorio, `NodeRegistry`, `HeartbeatBackgroundService`, `RecoveryBackgroundService`.

La idea es que el dominio no sepa de Docker ni de HTTP, y que la resiliencia (probe + claim) quede en infraestructura sin ensuciar las reglas de negocio.

---

## Flujo normal de un pago

1. El cliente hace `POST /pay` con `externalTransactionId`, `amount` y `currency`.
2. Nginx elige un nodo (round-robin).
3. El nodo intenta **insertar** la transacción. Si el id ya existe, no crea otra (idempotencia de entrada).
4. Marca `Status = Processing` y `OwnerNode =` nodo actual.
5. Simula trabajo lento (~**10 segundos**, con log por segundo para poder observar el corte).
6. Solo el dueño actual puede completar: un `UPDATE` condicional pasa a `Completed`.

Ejemplo de request:

```http
POST http://localhost:8080/pay
Content-Type: application/json

{
  "externalTransactionId": "31",
  "amount": 10.5,
  "currency": "EUR"
}
```

Respuesta típica:

```json
{
  "transactionId": "...",
  "status": "Completed",
  "ownerNode": "Node2"
}
```

`ownerNode` refleja quién **terminó** el trabajo (puede no ser quien lo recibió primero si hubo failover).

---

## Heartbeats: cómo se detecta la caída

Cada nodo corre un `BackgroundService` que, periódicamente, hace `GET /heartbeat` al resto.

Estado en memoria: `NodeRegistry` (vivo / caído, último éxito, fallos consecutivos).

Configuración actual (`appsettings`):

| Parámetro | Valor | Efecto |
|-----------|-------|--------|
| `IntervalMs` | 2000 | Probe cada 2 s |
| `TimeoutSeconds` | 2 | Timeout por probe |
| `MissedProbesBeforeOffline` | 2 | 2 fallos seguidos → offline |

En la práctica, un nodo se marca offline en pocos segundos tras un `docker stop`. Cuando vuelve a responder, se marca online de nuevo.

El heartbeat **no mueve dinero**: solo actualiza salud. Eso evita mezclar “está vivo” con “quién procesa qué”.

---

## Recovery: cómo se asume una transacción huérfana

Otro `BackgroundService` revisa el registry. Si hay un compañero offline:

1. Busca transacciones `Processing` con `OwnerNode =` nodo caído.
2. Intenta **reclamarlas** con un update atómico:

```sql
UPDATE transactions
SET "OwnerNode" = @currentNode, "UpdatedAt" = @now
WHERE "Id" = @id
  AND "Status" = 'Processing'
  AND "OwnerNode" = @offlineNode;
```

3. Si `rows affected = 1` → este nodo ganó el claim y continúa el mismo flujo de procesamiento.
4. Si `rows affected = 0` → otro nodo ya la tomó; no hace nada.

Completar también es condicional (`TryCompleteIfOwnerAsync`): solo el `OwnerNode` actual puede pasar a `Completed`. Así se evita que un nodo moribundo, con estado viejo en memoria, “complete” una tx que ya cambió de dueño.

### ¿Y si el recuperador también cae?

El mismo ciclo se repite:

```text
Node1 procesa TX-99 y muere
        ↓
Node2 la reclama y también muere
        ↓
Node3 detecta a Node2 offline
        ↓
Node3 reclama TX-99 y la completa
```

No hay elección de líder global: el “líder temporal” de una tx es simplemente su `OwnerNode` en PostgreSQL.

---

## Idempotencia y double-spend

Se evitan dos carreras distintas:

1. **Misma solicitud repetida / retry de Nginx**  
   Inserción protegida por unicidad de `ExternalTransactionId`. Si la tx ya existe y sigue en `Processing`, el nodo que recibe el retry **espera** el estado terminal y responde el resultado final.

2. **Dos nodos sanos quieren recuperar la misma huérfana**  
   No se hace “leer → decidir → escribir”. El claim es un solo `UPDATE ... WHERE`, de modo que solo uno gana.

En el apagado del dueño original, el procesamiento local se cancela (`ApplicationStopping`), se responde `503` y Nginx reenvía a un nodo sano. El trabajo real lo termina quien ganó el claim, no el proceso que se está yendo.

---

## Variables de entorno relevantes

| Variable | Uso |
|----------|-----|
| `NODE_NAME` | Identidad del nodo (`Node1`, `Node2`, `Node3`) |
| `ConnectionStrings__DefaultConnection` | PostgreSQL (Compose la inyecta al cluster local) |
| `ASPNETCORE_URLS` | `http://+:80` dentro de la red Docker |

La lista de peers vive en configuración `Nodes` (URLs internas `http://node1:80`, etc.).

---

## Simulación de fallo (chaos)

### Manual

1. Asegúrate de que **Docker Desktop esté corriendo**.
2. Levantar el stack: `docker compose up --build`
3. Enviar un pago (usa un `externalTransactionId` nuevo cada vez):

```bash
curl -X POST http://localhost:8080/pay ^
  -H "Content-Type: application/json" ^
  -d "{\"externalTransactionId\":\"TX-chaos-1\",\"amount\":10.5,\"currency\":\"EUR\"}"
```

En Postman, el body queda así:

```json
{
  "externalTransactionId": "TX-chaos-1",
  "amount": 10.5,
  "currency": "EUR"
}
```

4. En cuanto veas en logs algo como `Processing TX-chaos-1... 3/10s`, mata el dueño:

```bash
docker stop node1
```

5. Observa los logs de los nodos vivos. La historia debería parecerse a:

```text
[Node1] Processing TX-chaos-1... 3/10s
[Node1] Application is shutting down...
[Node1] Processing TX-chaos-1 canceled ... Leaving transaction for recovery.
[Node2] Heartbeat timeout. Node1 is offline.
[Node2] Found 1 orphan transaction(s) from Node1.
[Node2] Transaction TX-chaos-1 claimed.
[Node2] Processing TX-chaos-1...
[Node2] Transaction TX-chaos-1 completed.
```

El cliente, vía Nginx, debería terminar en **200** con `status: Completed` y `ownerNode` del nodo que cerró la tx.

Para reincorporar el nodo:

```bash
docker start node1
```

### Script de demo (bonus)

El script automatiza el ciclo completo: levanta el compose si hace falta, envía un pago con el body completo, detiene el nodo que lo está procesando y muestra el resultado + logs del failover.

**Requisito:** Docker Desktop debe estar abierto y corriendo antes de ejecutarlo.

Desde la raíz del proyecto, en PowerShell:

```powershell
cd C:\Users\ASUS\Desktop\newProjects\SolidarityGrid
.\scripts\demo-chaos.ps1
```

Si PowerShell bloquea la ejecución de scripts:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\demo-chaos.ps1
```

Al terminar, puedes volver a levantar el nodo caído con `docker start node1` (o el nombre que indique el script).

---

## Decisiones de diseño (resumen)

- **HTTP heartbeats en lugar de gossip/UDP** — suficiente para 3 nodos, fácil de depurar y de loguear.
- **PostgreSQL como coordinador** — cumple “sin cola externa” y da atomicidad real para el claim.
- **Background services** — el monitoreo no bloquea el request path más de lo necesario.
- **Nginx delante** — el cliente habla con un solo puerto; los nodos siguen siendo peers entre sí.
- **Clean Architecture + repositorio** — separa dominio, casos de uso e infraestructura; el claim SQL queda encapsulado donde corresponde.
- **Logs narrativos** — el criterio de evaluación pide que los logs cuenten la historia; cada paso de probe, claim y complete está pensado para eso.

---
