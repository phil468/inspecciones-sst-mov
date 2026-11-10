# Manual de usuario: Inspecciones SST

| | |
|---|---|
| **Versión** | 1.1 |
| **Última actualización** | 6 de noviembre de 2026 |
| **Para quién es** | Inspectores, responsables, visores y administradores |

Esta guía explica cómo usar la aplicación de inspecciones de Movitécnica. No necesitas conocimientos técnicos.

> Lo que ves en la aplicación depende de tu rol. Si te falta una opción de esta guía, consulta con el administrador.

## Contenido

1. [Qué puedes hacer](#1-qué-puedes-hacer)
2. [Conceptos básicos](#2-conceptos-básicos)
3. [Cómo funciona una inspección](#3-cómo-funciona-una-inspección)
4. [Iniciar sesión](#4-iniciar-sesión)
5. [La pantalla de inicio](#5-la-pantalla-de-inicio)
6. [Registrar una inspección](#6-registrar-una-inspección)
7. [La lista de inspecciones](#7-la-lista-de-inspecciones)
8. [Mis Inspecciones: levantar hallazgos](#8-mis-inspecciones-levantar-hallazgos)
9. [Trabajar sin conexión](#9-trabajar-sin-conexión)
10. [Cuando dos personas cambian lo mismo](#10-cuando-dos-personas-cambian-lo-mismo)
11. [Notificaciones por correo](#11-notificaciones-por-correo)
12. [Administración](#12-administración)
13. [Casos a tomar en cuenta](#13-casos-a-tomar-en-cuenta)
14. [Preguntas frecuentes](#14-preguntas-frecuentes)
15. [Glosario](#15-glosario)

## 1. Qué puedes hacer

- Registrar inspecciones con sus hallazgos y fotos, incluso sin internet.
- Asignar a cada hallazgo quién debe corregirlo y quién puede verlo.
- Subir la foto que demuestra que un hallazgo se corrigió.
- Revisar y aprobar esas fotos.
- Enviar notificaciones por correo a las personas asignadas.
- Descargar la inspección en Excel.

La aplicación funciona en el navegador y en celulares Android.

## 2. Conceptos básicos

**Inspección:** el registro de una visita o revisión de seguridad. Tiene empresa, sede, áreas, inspectores y resultados.

**Resultado o hallazgo:** cada cosa observada durante la inspección. Tiene descripción, nivel de riesgo, estado y fotos.

### Estados de un hallazgo

| Estado | Significa |
|---|---|
| **Buena Práctica** | Algo que se hace bien y vale la pena destacar |
| **Cumplimiento** | Cumple lo requerido |
| **Pendiente** | Hay que corregirlo |
| **Ejecutado** | Ya se corrigió y el inspector aprobó la evidencia |

### Quién participa en un hallazgo

| Participante | Qué hace |
|---|---|
| **Inspector** | Firma la inspección y aprueba o rechaza las fotos |
| **Responsable** | Queda a cargo del hallazgo y recibe los correos |
| **Responsable de levantamiento** | Corrige el hallazgo, sube la foto final y recibe los correos |
| **Visor** | Puede ver el hallazgo y recibe los correos |

Solo el **responsable de levantamiento** puede subir la foto final. Si el responsable también va a corregir el hallazgo, asígnalo en ambos lugares.

## 3. Cómo funciona una inspección

Estos son los pasos de una inspección, desde que se registra hasta que no quedan hallazgos por corregir.

```mermaid
flowchart TD
    A[Paso 1: Se registra la inspección] --> B[Paso 2: Se sincroniza]
    B --> C[Paso 3: Se avisa con la campana]
    C --> D[Paso 4: Se corrige el problema]
    D --> E[Paso 5: Se sube la foto final]
    E --> F{Paso 6: El inspector revisa la foto}
    F -->|Aprueba| G[Hallazgo Ejecutado]
    F -->|Rechaza| D
    G --> H[Paso 7: Se avisa por correo]
    H --> I[Paso 8: La inspección termina cuando no quedan hallazgos pendientes]
```

| Paso | Quién | Qué hace | Ten en cuenta |
|---|---|---|---|
| **1. Registrar** | Quien registra y los inspectores | Completa los datos, firma y agrega los hallazgos | Funciona sin internet |
| **2. Sincronizar** | La aplicación | Envía la inspección al servidor | Ocurre sola al haber conexión. Todavía nadie recibe correo |
| **3. Avisar** | Quien la registró o un inspector | Pulsa la **campana** | Si nadie la pulsa, los asignados no reciben correo |
| **4. Corregir** | Responsable de levantamiento | Corrige el problema en campo | Consulta la fecha límite con el inspector |
| **5. Dar evidencia** | Responsable de levantamiento | Sube la foto final | Necesita internet. El inspector no recibe un correo por cada foto, para no saturarlo. Avísale si es urgente |
| **6. Revisar** | Inspector | Aprueba o rechaza la foto | Si la rechaza, se vuelve al paso 4 |
| **7. Informar** | La aplicación | Envía un correo a las personas del hallazgo | Ocurre sola al aprobar o rechazar |
| **8. Terminar** | Nadie | No hay que cerrar nada | La inspección termina cuando sus hallazgos dejan de estar pendientes |

El Excel se puede descargar en cualquier momento.

### Fecha límite para corregir

Al registrar un hallazgo **Pendiente**, la aplicación calcula su fecha límite según el riesgo:

| Riesgo | Plazo desde la inspección |
|---|---|
| **Alto** | 2 días |
| **Medio** | 7 días |
| **Bajo** | 15 días |

La fecha se ve al abrir la inspección en el formulario, pero no en **Mis Inspecciones** ni en el correo. Por eso conviene que el inspector se la comunique al responsable.

> La aplicación no envía recordatorios cuando se acerca o vence la fecha. Hay que hacer el seguimiento en **Mis Inspecciones**.

### Qué estado elegir al registrar

- Deja el hallazgo en **Pendiente** si hay que corregirlo después. Así queda la foto final y la aprobación del inspector.
- Elige **Ejecutado** solo si se corrigió durante la inspección.
- Elige **Cumplimiento** o **Buena Práctica** si no hay nada que corregir.

## 4. Iniciar sesión

<img src="manual/img/01-login.png" alt="Pantalla de inicio de sesión" width="280">

Puedes entrar de dos formas:

- **Con correo y contraseña:** escribe tus datos y pulsa el botón para iniciar sesión.
- **Con tu cuenta de Microsoft:** usa tu cuenta corporativa. La primera vez se crea tu usuario.

Ten en cuenta que:

- Después de 5 intentos fallidos debes esperar un minuto.
- La sesión dura 30 días. Después tendrás que volver a entrar, pero **tus inspecciones pendientes no se pierden**.

La primera vez necesitas internet, porque la aplicación descarga los datos para trabajar.

## 5. La pantalla de inicio

<img src="manual/img/02-inicio.png" alt="Pantalla de inicio" width="280">

Aquí ves tu usuario y el **estado de sincronización**:

- **Total:** inspecciones guardadas en tu dispositivo.
- **Sincronizados:** las que ya están en el servidor.
- **Pendientes:** las que aún no se han enviado.

La barra inferior te lleva a:

| Opción | Para qué sirve |
|---|---|
| **Inicio** | Volver a esta pantalla |
| **Nueva** | Registrar una inspección |
| **Inspecciones** | Ver y gestionar todas las inspecciones |
| **Mis Inspecciones** | Ver las inspecciones donde participas |
| **Menú** | Mantenimiento y cierre de sesión |

## 6. Registrar una inspección

<img src="manual/img/04-nueva-inspeccion.png" alt="Formulario de nueva inspección" width="280">

1. Pulsa **Nueva**.
2. Completa los **datos de la empresa**: empresa y sede.
3. Elige el **tipo de inspección**: Planeada, No Planeada u Otro.
4. Completa los **datos de la inspección**: número de registro, fecha, zona, objetivo y conclusiones.
5. Selecciona las **áreas inspeccionadas**.
6. Selecciona a los **inspectores**. Puedes buscarlos por nombre o DNI.
7. Cada inspector firma en su recuadro.
8. Agrega los **resultados**, uno por cada hallazgo.
9. Guarda la inspección.

Los campos con `*` son obligatorios. Cada resultado debe tener descripción.

### Cómo agregar un resultado

1. Pulsa el botón para agregar un resultado.
2. Escribe la **descripción** y elige el **nivel de riesgo**: Alto, Medio o Bajo.
3. Asigna al **responsable**, a los **visores** y a los **responsables de levantamiento**.
4. Toma la **foto inicial**.
5. Indica la **acción a tomar** y el **estado**.

> **Consejo:** no te preocupes por el tamaño de las fotos. La aplicación las reduce sola, sin que pierdan el detalle necesario.

## 7. La lista de inspecciones

<img src="manual/img/03-lista-inspecciones.png" alt="Lista de inspecciones" width="280">

Usa el buscador y los filtros de **sede** y **estado** para encontrar una inspección. **Limpiar** quita los filtros.

La inspección aparece como **Pendiente** si tiene algún hallazgo por corregir.

| Icono | Acción |
|---|---|
| Nube | Muestra si ya está sincronizada |
| Campana | Envía notificaciones por correo |
| Documento | Descarga la inspección en Excel |
| Lápiz | Edita la inspección |
| Papelera | Elimina la inspección |

### Sincronizar a mano

Pulsa el icono de sincronización, arriba. Envía tus cambios y descarga **todos** los datos. Úsalo cuando veas algo desactualizado.

> Si eliminas una inspección, también desaparece de los demás dispositivos. Hazlo solo si estás seguro.

## 8. Mis Inspecciones: levantar hallazgos

<img src="manual/img/05-mis-inspecciones.png" alt="Mis Inspecciones" width="280">

Aquí aparecen las inspecciones donde participas. Cada tarjeta resume cuántos hallazgos hay por estado. Al bajar en la lista se cargan más.

Pulsa una inspección para ver el detalle.

<img src="manual/img/06-detalle-inspeccion.png" alt="Detalle de una inspección" width="280">

Aquí se hacen los pasos 4 a 6 del [proceso de una inspección](#3-cómo-funciona-una-inspección).

### Si eres responsable de levantamiento

1. Abre la inspección y busca tu hallazgo.
2. Corrige el problema en campo.
3. Pulsa **Subir foto de levantamiento** y toma o elige la foto.
4. Si es urgente, avisa al inspector de que ya subiste la foto.
5. Espera su revisión.

Si la rechazan, corrige lo que indique el motivo y sube otra foto.

### Si eres inspector

1. Abre la inspección.
2. Revisa la foto de levantamiento.
3. Pulsa **Aprobar** o **Rechazar**.

Al aprobarla, el hallazgo pasa a **Ejecutado** y se guarda la fecha de cierre. Al rechazarla, sigue **Pendiente**.

> **Si rechazas, escribe siempre el motivo.** El responsable lo recibe por correo y sabrá qué corregir. Hazlo desde **Mis Inspecciones**, porque el formulario de edición no lo pide.

No recibes un correo por cada foto subida, para no saturar tu bandeja. Entra a tus inspecciones con frecuencia.

Puedes tocar cualquier foto para verla en grande.

> Subir, aprobar y rechazar fotos necesita internet.

## 9. Trabajar sin conexión

Puedes registrar y editar inspecciones sin internet. Todo se guarda en tu dispositivo y se envía solo cuando vuelve la conexión.

| Sin conexión **puedes** | Necesitas conexión para |
|---|---|
| Crear y editar inspecciones | Iniciar sesión por primera vez |
| Tomar fotos iniciales | Subir, aprobar y rechazar fotos de levantamiento |
| Consultar lo ya descargado | Enviar notificaciones |
| | Descargar el Excel |
| | Ver fotos que aún no abriste en esta sesión |
| | Mantenimiento |

La aplicación sincroniza cada 5 minutos y al recuperar la conexión.

Si una inspección no se pudo enviar, verás el motivo en la lista, bajo **No sincronizada**. Las demás se envían con normalidad.

> **Importante:** antes de cambiar de celular o borrar los datos del navegador, comprueba que **Pendientes** esté en 0.

## 10. Cuando dos personas cambian lo mismo

Si otra persona cambió una inspección mientras tú trabajabas en ella, la aplicación te avisa. **Tus cambios no se pierden**: siguen guardados en tu dispositivo hasta que decidas.

<img src="manual/img/07-aviso-conflicto.png" alt="Aviso de cambios en conflicto" width="280">

1. Pulsa **Entendido**.
2. En **Inspecciones**, busca la inspección marcada y pulsa **Resolver**.

<img src="manual/img/08-boton-resolver.png" alt="Botón Resolver en la lista" width="280">

3. Elige qué versión conservar.

<img src="manual/img/09-resolver-conflicto.png" alt="Opciones para resolver un conflicto" width="280">

| Opción | Qué pasa |
|---|---|
| **Conservar la mía** | Tus cambios reemplazan lo que hizo la otra persona |
| **Usar la del servidor** | Se descartan tus cambios y ves lo que hizo la otra persona |
| **Decidir después** | No cambia nada; la inspección sigue pendiente |

> **Antes de decidir,** si puedes, habla con la otra persona. La elección vale para toda la inspección, y no se puede deshacer.

Necesitas conexión para resolverlo.

## 11. Notificaciones por correo

Los correos llegan en estos momentos:

| Momento | Quién lo recibe | Cómo se envía |
|---|---|---|
| Se pulsa la **campana** | Las personas asignadas a los hallazgos de la inspección | A mano |
| El inspector aprueba o rechaza una foto | Las personas asignadas a ese hallazgo | Solo |

Registrar o sincronizar una inspección y subir una foto **no envían correo**. Los inspectores tampoco reciben estos correos, salvo que estén asignados a un hallazgo.

### Enviar el aviso con la campana

1. En **Inspecciones**, pulsa la **campana**.
2. Confirma el envío.

La inspección debe estar **sincronizada** y necesitas conexión. Pueden enviarlo quien la registró, sus inspectores y los administradores.

### Qué dice el correo

Cada persona recibe un solo correo con sus hallazgos:

- **Inspección Completada**, si todos sus hallazgos están cerrados.
- **Resultados Pendientes**, si tiene alguno por atender. Incluye un botón para abrir la inspección y, si una foto fue rechazada, el motivo.

### Cuándo puede no llegar

- La persona no tiene un correo registrado.
- Tiene una foto esperando revisión. El correo se omite hasta que el inspector la revise.
- Al aprobar o rechazar una foto, tiene otro hallazgo sin foto final, aunque sea de **Cumplimiento** o **Buena Práctica**.

En esos casos, revisa **Mis Inspecciones**: ahí siempre está el estado actual.

## 12. Administración

Estas opciones solo aparecen si tienes los permisos necesarios. Entra desde **Menú** o desde **Mantenimiento** en la pantalla de inicio.

| Sección | Para qué sirve |
|---|---|
| **Empresas, Sedes, Áreas y Cargos** | Datos que se eligen en las inspecciones |
| **Campañas** | Periodos de trabajo |
| **Personal** | Personas de la empresa, sus datos y su correo |
| **Usuarios** | Cuentas de acceso y sus roles |
| **Roles y Permisos** | Qué puede hacer cada rol |

### Roles de acceso

| Rol | Pensado para |
|---|---|
| **Administrador** | Control total |
| **Supervisor** | Inspecciones y catálogos |
| **Operador** | Crear y editar inspecciones |
| **Personal** | Ver sus inspecciones. Es el rol de los usuarios nuevos |

### Dar acceso a una persona

- Si usa cuenta de Microsoft, solo debe iniciar sesión.
- También puedes darle acceso al seleccionarla en una inspección, con conexión. La aplicación pedirá su correo si falta. Esa persona no recibe un correo de bienvenida ni una contraseña: debe entrar con su cuenta de Microsoft.

Para que alguien vea sus inspecciones, su usuario debe estar **vinculado a su registro de personal**.

> Después de cambiar el rol de alguien, esa persona debe cerrar sesión y volver a entrar.

Los cambios en catálogos pueden tardar hasta una hora en llegar a otros dispositivos. Para verlos de inmediato, usa **Sincronizar**.

## 13. Casos a tomar en cuenta

| Caso | Qué hacer |
|---|---|
| Compartes un dispositivo | Cierra sesión al terminar |
| Vas a una zona sin señal | Abre antes la aplicación con internet para tener datos recientes |
| Perdiste el celular | Avisa al administrador para que corte el acceso |
| Una persona dejó la empresa | Márcala como cesada en Personal y desactiva su usuario |
| Foto muy pesada o inválida | Usa una foto JPG, PNG o WebP |
| Una inspección no se envía | Lee el motivo en la lista y vuelve a sincronizar |
| Hallazgo sin personas asignadas | Nadie recibirá correo por él. Asigna a alguien |
| Hallazgo sin responsable de levantamiento | Nadie podrá subir la foto final. Asigna a alguien |
| El responsable ve **Subir foto** pero le da error | Agrégalo también como responsable de levantamiento |
| Asignaste a alguien sin conexión | La aplicación no comprobó su correo ni su acceso. Revísalo cuando tengas internet |

## 14. Preguntas frecuentes

**¿Se pierde lo que hice sin internet?**
No. Queda guardado en tu dispositivo y se envía al recuperar la conexión. Solo se pierde si borras los datos del navegador o de la aplicación antes de sincronizar.

**No veo una inspección en Mis Inspecciones.**
Debes estar asignado a ella y tu usuario debe estar vinculado a tu registro de personal. Pulsa **Sincronizar** y, si sigue sin aparecer, consulta con el administrador.

**Me dice que mi sesión venció.**
Vuelve a iniciar sesión. Tus pendientes se enviarán después.

**No se ve una foto.**
Revisa tu conexión. Las fotos del servidor solo las ve quien tiene acceso a esa inspección.

**Veo datos viejos.**
Pulsa **Sincronizar** en la lista de inspecciones.

**No me llegó el correo.**
Revisa el correo no deseado y confirma con el administrador que tu correo esté registrado. Si fue al crear la inspección, pregunta si ya pulsaron la campana. También hay [casos en que no se envía](#cuándo-puede-no-llegar).

**Subí la foto y nadie la revisa.**
Avisa al inspector. No recibe un correo por cada foto subida, y la verá cuando abra la inspección.

**¿Cómo cierro una inspección?**
No hace falta cerrarla. Termina cuando ninguno de sus hallazgos sigue **Pendiente**.

**¿Quién puede ver las fotos?**
Solo quien tiene acceso a la inspección. No existe un enlace público.

**No veo una opción que aparece en este manual.**
Depende de tu rol. Consulta con el administrador.

## 15. Glosario

| Término | Significado |
|---|---|
| **Sede** | Lugar donde se hace la inspección |
| **Hallazgo o resultado** | Cada cosa observada en una inspección |
| **Levantamiento** | Corregir un hallazgo |
| **Foto inicial** | Evidencia del hallazgo |
| **Foto final** | Evidencia de que se corrigió |
| **Sincronizar** | Intercambiar datos entre tu dispositivo y el servidor |
| **Pendiente de sincronizar** | Guardado en tu dispositivo, aún sin enviar |
| **Conflicto** | Dos personas cambiaron la misma inspección |

## Historial de cambios

| Versión | Fecha | Cambios |
|---|---|---|
| 1.1 | 06/11/2026 | Proceso completo de una inspección, fechas límite y cuándo llegan los correos |
| 1.0 | 06/11/2026 | Primera versión |
