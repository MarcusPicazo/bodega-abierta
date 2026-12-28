# Privacidad y datos personales

Qué datos personales guarda Bodega Abierta, dónde están y cómo atender a alguien que pide ver o borrar los
suyos. Es una guía técnica para quien opera el sistema, **no es asesoría legal ni un aviso de privacidad**:
cada banco de alimentos es responsable de los datos que captura y debe publicar su propio aviso, revisado por
una persona especialista en la ley mexicana (LFPDPPP).

## 1. Qué datos hay

| Persona | Datos personales | Tabla | ¿Se exporta y anonimiza? |
|---|---|---|---|
| Donante | Nombre, correo, teléfono | `Donors` | Sí |
| Donante | Notas del donativo (texto libre: pueden nombrar a alguien) | `DonationIntakes.Notes` | Sí |
| Beneficiario | Nombre, teléfono | `Beneficiaries` | Sí |
| Beneficiario | Historial de entregas (qué día recogió) | `Distributions` | Se exporta; queda ligado a un registro sin nombre |
| Donante con cuenta del portal | Correo, nombre, contraseña (solo su hash) | `UserAccounts` | Se anonimiza junto con el donante |
| Personal | Correo, nombre, contraseña (solo su hash) | `UserAccounts` | **Todavía no** |
| Personal | Nombre de quien recibió el donativo | `DonationIntakes.ReceivedBy`, `StockMovements.Actor` | **Todavía no** |
| Todas | Valores antes y después de cada cambio | `AuditEntries` | Se tachan al anonimizar |

Un donante o beneficiario que es una organización también puede tener datos personales (el teléfono de una
persona de contacto), así que se trata igual.

**No guardes** en las notas datos que no hagan falta: padecimientos, situación migratoria, religión, ni
nada parecido. La ley los llama datos sensibles y piden un consentimiento aparte.

## 2. Reglas del código

- Se pide lo mínimo: correo y teléfono son opcionales.
- Los logs no llevan datos personales: se registran ids, nunca nombres, teléfonos ni correos.
- Cada banco solo ve a sus personas (filtro por banco en todas las consultas).
- Las cuentas de usuario y los tokens nunca se copian a la auditoría.
- **Hueco conocido:** la auditoría sí copia el correo y el teléfono de los donantes mientras no se resuelva el
  `TODO(Marcus)` de `AuditSaveChangesInterceptor` (enmascararlos al escribir). Anonimizar los tacha después.
- Si agregas una columna con datos personales, súmala a `PersonalDataService` y a la tabla de arriba.

## 3. Atender una solicitud (derechos ARCO)

ARCO son acceso, rectificación, cancelación y oposición. Solo una persona con rol `Coordinator` puede
atenderlas. Antes de responder, **confirma que quien pide es la persona** o su representante.

| Derecho | Cómo se hace |
|---|---|
| Acceso | `GET /api/v1/donors/{id}/personal-data` o `GET /api/v1/beneficiaries/{id}/personal-data` |
| Rectificación | Donantes: `PUT /api/v1/donors/{id}`. Beneficiarios: todavía no hay endpoint para editar |
| Cancelación | `POST .../{id}/anonymize` con `If-Match` (la versión del último `GET`) |
| Oposición | Donantes: desactivar con `PUT /api/v1/donors/{id}` (`isActive: false`) |

Anonimizar **no se puede deshacer**. Quita el nombre, el correo, el teléfono y las notas, desactiva el
registro y tacha los valores en la auditoría. Los kilos y las fechas se quedan, sin nadie a quien ligarlos,
para que el inventario y los reportes sigan cuadrando.

Si el beneficiario tiene una recolección programada a futuro, la API responde 422
`privacy.pending_distribution`: primero se entrega y después se anonimiza.

La ley marca plazos para responder. Confírmalos con quien lleve lo legal del banco y anota la fecha de cada
solicitud.

## 4. Respaldos

Un respaldo anterior todavía contiene a la persona. Por eso los respaldos se cifran, los ve solo quien opera
el sistema y se borran al terminar su plazo de conservación (ver [runbook](runbook.md), sección 4). Si
restauras un respaldo viejo, **vuelve a anonimizar** a quienes lo habían pedido después de esa fecha: lleva
una lista de esos ids, sin nombres.
