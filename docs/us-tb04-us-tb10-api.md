# US-TB04 y US-TB10 · Vista previa distribuida y recuperación de la aprobación

| Método y ruta | Rol | Resultado |
| --- | --- | --- |
| `POST /api/v1/evaluation-scenarios/{scenarioId}/distributed-simulations/preview` | Analista o jefe de adquisiciones | `200` con la distribución automática y, si es viable, la variante fijada. |
| `GET /api/v1/simulations/{runId}/approval-outcome` | Jefe de adquisiciones | `200` con el estado `Issued` o `NotConfirmed` para la ejecución solicitada. |

Usar el JWT vigente del usuario. La API devuelve `401` sin autenticación y `403` si el rol carece de permiso.

## US-TB04 · Probar una oferta fijada

Enviar el ID del ítem solicitado y el de la cotización verificada que se desea fijar.

```json
{
  "requestedItemId": "baddddaf-d55c-452c-88f5-9a754e1d56ef",
  "quotationId": "73f37073-db17-4dd2-aa2a-072bee96e69c"
}
```

- `baseline` muestra la combinación automática. `variant` conserva las otras asignaciones y sustituye la del ítem fijado. Ambas incluyen `isComplete`, `totalPen`, `allocations` y `uncoveredItemIds`.
- `differencePen` se calcula como el total de la variante menos el de la combinación automática. Un valor positivo indica un mayor costo. Una base de PEN 500 y una variante de PEN 700 producen una diferencia de PEN 200.
- `candidates` contiene las alternativas por ítem y sus exclusiones. Si la cotización fijada no es elegible, `canUseVariant` es `false`, `variant` y `differencePen` son `null`, e `issues` incluye el ID del ítem y los motivos. La misma regla de la simulación oficial exige una sola línea verificada y asociada al ítem, cantidad suficiente y unidad compatible. También se aplican los requisitos obligatorios, la vigencia comercial y la habilitación del proveedor.
- `operationDate` y `exchangeRate` identifican la fecha comercial y la tasa compartida por las dos combinaciones cuando hay ofertas en USD. La vista previa carece de `simulationRunId`. Para aprobar se usa una ejecución oficial guardada.

Un UUID vacío o inválido en el cuerpo devuelve `400`. Un escenario desconocido o un ítem u oferta verificada fuera de la solicitud devuelven `404`. Un escenario obsoleto devuelve `409`, y un escenario que no cumple las reglas generales de evaluación devuelve `422`. Si se requiere un tipo de cambio vigente y la fuente no está disponible, devuelve `503`.

## US-TB10 · Consultar la emisión tras reconectar

Guardar el `simulationRunId` de la decisión oficial. Tras iniciar sesión de nuevo, llamar al `GET` con ese ID, sin cuerpo ni encabezado `Idempotency-Key`.

- `Issued` devuelve `award` con su ID, quién aprobó, cuándo y los totales registrados, y `orders` con las órdenes emitidas. En una adjudicación distribuida se recuperan todas las órdenes vinculadas. Cada elemento conserva su `purchaseOrderId`.
- `NotConfirmed` devuelve `award: null` y `orders: []`. Una aprobación de otra ejecución de la misma solicitud no cambia este resultado.
- Un `runId` desconocido devuelve `404`. Si existiera una adjudicación inconsistente sin órdenes vinculadas, la API devuelve `409` con el código `purchase_award_incomplete`.

La consulta usa los datos persistidos y sigue disponible si la simulación perdió vigencia para nuevas aprobaciones. Las rutas de aprobación mantienen sus controles de vigencia, presupuesto e idempotencia.

## Persistencia y pruebas

La vista previa es transitoria. La recuperación usa las ejecuciones, adjudicaciones y órdenes existentes. Estas rutas funcionan con el esquema actual de PostgreSQL.

```powershell
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB04 -Level All
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB10 -Level All
```

Las pruebas de dominio de fijación están en `AdvancedPurchasingTests.cs`. Las pruebas de integración HTTP y persistencia están en `PurchasingDecisionAcceptanceTests.cs`, y los escenarios Gherkin ejecutables están en `PurchasingDecisionRecovery.feature`.
