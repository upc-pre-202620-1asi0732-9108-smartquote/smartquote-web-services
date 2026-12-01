# US-TB02 y US-TB09 · Borradores y ocurrencias

El backend guarda los datos parciales en SupplyRequests. La operación de envío valida el contenido y crea o actualiza la solicitud formal. Se necesita una cuenta activa con rol `ProductionSpecialist` para usar los contratos de borradores.

## US-TB09 · Solicitud puntual

| Operación | Respuesta |
| --- | --- |
| `POST /api/v1/purchase-request-drafts` | `201`, borrador propio con `draftId` y `version`. Acepta una captura parcial, incluso `{}`. |
| `GET /api/v1/purchase-request-drafts?page=1&pageSize=20` | `200`, borradores puntuales propios que aún están abiertos. |
| `GET /api/v1/purchase-request-drafts/{draftId}` | `200`, contenido y versión. Tras el envío devuelve el mismo borrador con su `requestId`. |
| `PUT /api/v1/purchase-request-drafts/{draftId}` | `200`, reemplaza el contenido completo del borrador y devuelve la nueva versión. |
| `POST /api/v1/purchase-request-drafts/{draftId}/submit` | `200`, solicitud enviada. Repetir el envío devuelve la misma solicitud, sin crear una segunda. |

El cuerpo de creación contiene `requiredDate`, `priority` e `items`; cualquiera puede faltar durante la captura. Para editar se envían `expectedVersion` y `content`. El siguiente ejemplo conserva un requisito incompleto. Usar una fecha futura al enviarlo.

```json
{
  "expectedVersion": 1,
  "content": {
    "requiredDate": null,
    "priority": "Normal",
    "items": [
      {
        "description": "Alimento de crecimiento para pollos",
        "quantity": 800,
        "unitOfMeasure": "kg",
        "requirements": [
          {
            "name": "Proteína cruda",
            "operator": "GreaterThanOrEqual",
            "expectedValue": null,
            "unitOfMeasure": "%",
            "isMandatory": true
          }
        ]
      }
    ]
  }
}
```

Para enviar, completar primero la captura y luego usar `{"expectedVersion": 2}` con la última versión devuelta. Un borrador de otro especialista responde `404`.

## US-TB02 · Ajuste de una ocurrencia

1. Obtener el `requestId` de la ocurrencia en `GET /api/v1/recurring-request-schedules/{scheduleId}`.
2. Leer `GET /api/v1/purchase-requests/{requestId}/draft` para obtener `scheduleOccurrenceId`, versión y contenido actual.
3. Guardar con `PUT /api/v1/purchase-requests/{requestId}/draft/capture` usando el mismo contrato de edición del borrador puntual. Esta captura solo afecta a esa ocurrencia.
4. Enviar con `POST /api/v1/purchase-requests/{requestId}/submit`, pasando la versión devuelta por la captura.

Si faltan datos, el envío responde `422` con `code: invalid_request_draft` y un mapa `errors`, por ejemplo `items[0].requirements[0].expectedValue`. El contenido se conserva. Ante `409` de concurrencia, recuperar el borrador o la solicitud y leer el estado antes de reintentar. Una ocurrencia generada antes de la migración abre con los valores de su solicitud recurrente original.

El `PUT .../draft` anterior mantiene el contrato de edición completa. Cuando ya existe una captura parcial, ese PUT responde `409` para proteger los cambios. El consumidor puede recuperarlos con el nuevo GET y continuar mediante `/draft/capture`. La plantilla y las siguientes ocurrencias se mantienen independientes.

## Migración y pruebas

EF Core añade `supply_requests.purchase_request_drafts` con un contenido parcial versionado, propietario, referencia de recurrencia y recibo de envío puntual. Aplicar las migraciones con el mecanismo del README, usando el contexto `SupplyRequestsDbContext`.

- Unitarias: `PurchaseRequestDraftTests.cs`.
- HTTP y PostgreSQL: `RequestDraftAcceptanceTests.cs`, con los seis escenarios del informe y verificaciones de concurrencia.
- BDD: `PurchaseRequestDrafts.feature`.

```powershell
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB02 -Level All
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB09 -Level All
```
