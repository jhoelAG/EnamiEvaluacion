# Cómo trabajar en el proyecto (equipo)

Guía para los integrantes del equipo: ejecutar el proyecto en su computador, modificarlo y publicarlo en Azure.

## 1. Lo que hay que instalar (una vez)

| Programa | Para qué | Dónde |
|---|---|---|
| **.NET 10 SDK** | Compilar y ejecutar el proyecto | https://dotnet.microsoft.com/download (se instala junto a otras versiones, sin afectarlas) |
| **Git** | Bajar y subir el código | https://git-scm.com (en Windows trae «Git Bash», que se usa para los scripts) |
| **Editor** | Programar | **Visual Studio 2026 Community** (Windows) o **VS Code** con la extensión **C# Dev Kit** (Windows, Mac o Linux) |
| **Azure CLI** | Solo para publicar en Azure | https://learn.microsoft.com/cli/azure/install-azure-cli |

No se necesita Docker ni instalar SQL Server.

## 2. Bajar el proyecto y ejecutarlo en su computador

```bash
git clone https://github.com/jhoelAG/EnamiEvaluacion.git
cd EnamiEvaluacion
dotnet run --project src/Enami.Web --launch-profile memoria
```

Se abre `http://localhost:5087`. Entre con `admin@enami.cl` y la contraseña de las cuentas de demostración que aparece en la pantalla de ingreso.

En Visual Studio: abra `EnamiEvaluacion.sln`, elija **Enami.Web** como proyecto de inicio y, en la flecha verde, el perfil **memoria**. Luego F5.

**Perfil «memoria»:** los datos se guardan solo mientras la aplicación está abierta y se pierden al cerrarla. Sirve para programar y probar sin tocar la base real del piloto.

**Importante: no conecte su copia local a la base de datos de Azure.** En modo desarrollo la aplicación crea usuarios de demostración y completa datos de prueba al iniciar, y ensuciaría los datos del piloto. Para trabajar con los datos reales use la página publicada.

**Planillas de ENAMI:** no están en GitHub, a propósito. Sin ellas la copia local parte sin productores ni faenas. Si las necesita, pídalas por un canal privado y cárguelas en *Cargar planillas* con el usuario administrador. Nunca las suba a GitHub.

## 3. Hacer cambios

```bash
git checkout desarrollo
git pull                          # siempre antes de empezar, para tener lo último
git checkout -b mi-cambio         # una rama para su cambio
# ... modifique y pruebe en su computador ...
dotnet test                       # las pruebas automáticas deben pasar
git add -A
git commit -m "Qué cambió y por qué"
git push -u origin mi-cambio
```

Luego, en GitHub, abra un **Pull Request** de `mi-cambio` hacia `desarrollo`. GitHub ejecuta las pruebas automáticamente; cuando estén en verde, se acepta («Merge»).

## 4. Publicar en Azure (cuando Jhoel no esté)

Requiere el rol **Colaborador** en el grupo de recursos `rg-enami-jhoel` (lo asigna Jhoel).

```bash
az login                                                        # con su correo de INACAP
az account set --subscription e828401f-957f-4e5b-91ea-ca16c4bccb07
git checkout desarrollo && git pull
bash scripts/probar-y-publicar.sh "Descripción del cambio"
```

El script compila, ejecuta las pruebas (si alguna falla, no publica), sube el código a GitHub y publica la web y la API. En Windows, ejecútelo desde **Git Bash**.

Para ver los recursos: https://portal.azure.com → grupo de recursos **rg-enami-jhoel** (web `enami-jhoel`, API `enami-jhoel-api`, base `EnamiEvaluacion` en `sql-enami-jhoel`, bots `bot01-mercado` y `bot03-aprobacion`). La base se puede consultar con el **Editor de consultas** del portal.

## 5. Reglas del equipo

- **Una persona publica a la vez.** Avise en el grupo antes de publicar.
- **Siempre `git pull` antes de empezar** y antes de publicar.
- **No cambie de plan de App Service** (B1/F1) ni borre recursos sin acordarlo: el crédito de Azure es de una sola cuenta.
- **Nunca comparta claves** (Banco Central, API, firma, contraseñas) por chat, correo ni GitHub.
- **No use datos reales de ENAMI** en pruebas ni los suba a GitHub.
- **Antes de la defensa, solo correcciones urgentes**, probadas en local primero.
