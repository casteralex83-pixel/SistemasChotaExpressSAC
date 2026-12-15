using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SistemaChotaExpress.Data;
using SistemaChotaExpress.Models;
using SistemaChotaExpress.Services;

namespace SistemaChotaExpress.Controllers
{
    [Authorize]
    public class EncomiendaController : Controller
    {
        private readonly AppDbContext _context;

        public EncomiendaController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar, string? estado)
        {
            try
            {
                var query = _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .Include(e => e.UsuarioRegistro)
                    .AsQueryable();

                if (!User.IsInRole("Gerente"))
                {
                    var emailActual = User.FindFirstValue(ClaimTypes.Email);
                    var nombreActual = User.Identity?.Name;
                    var usuarioActual = await _context.Usuarios
                        .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);
                    if (usuarioActual != null)
                    {
                        var agencia = usuarioActual.AgenciaAsignada;
                        ViewBag.AgenciaUsuario = agencia;
                        query = string.IsNullOrWhiteSpace(agencia)
                            ? query.Where(e => e.Id_Usuario == usuarioActual.Id_Usuario)
                            : query.Where(e =>
                                e.Id_Usuario == usuarioActual.Id_Usuario ||
                                e.OficinaActual == agencia ||
                                (e.ObjetoRuta != null && (e.ObjetoRuta.Origen == agencia || e.ObjetoRuta.Destino == agencia)));
                    }
                }

                if (!string.IsNullOrWhiteSpace(buscar))
                {
                    buscar = buscar.Trim().ToLower();
                    query = query.Where(e =>
                        e.CodigoSeguimiento.ToLower().Contains(buscar) ||
                        e.NombreRemitente.ToLower().Contains(buscar) ||
                        e.NombreDestinatario.ToLower().Contains(buscar) ||
                        (e.DniDestinatario != null && e.DniDestinatario.Contains(buscar)) ||
                        (e.DniRemitente != null && e.DniRemitente.Contains(buscar)));
                }

                if (!string.IsNullOrWhiteSpace(estado) && estado != "Todos")
                    query = query.Where(e => e.Estado == estado);

                var lista = await query.OrderByDescending(e => e.FechaRegistro).ToListAsync();

                ViewBag.Buscar = buscar;
                ViewBag.EstadoFiltro = estado ?? "Todos";
                return View(lista);
            }
            catch (Exception ex)
            {
                TempData["Error"] = "No se pudieron cargar las encomiendas: " + ex.Message;
                ViewBag.Buscar = buscar;
                ViewBag.EstadoFiltro = estado ?? "Todos";
                return View(new List<Encomienda>());
            }
        }

        [HttpGet]
        public async Task<IActionResult> Registrar()
        {
            ViewBag.Lugares = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();
            var totalCount = await _context.Encomiendas.CountAsync();
            ViewBag.SiguienteNumero = totalCount + 1;

            var emailActual = User.FindFirstValue(ClaimTypes.Email);
            var nombreActual = User.Identity?.Name;
            var usuarioActual = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);
            ViewBag.OrigenFijo = usuarioActual?.AgenciaAsignada;

            try
            {
                ViewBag.Conductores = await _context.Buses
                    .Where(b => !string.IsNullOrWhiteSpace(b.NombreConductor))
                    .Select(b => b.NombreConductor!)
                    .Distinct()
                    .ToListAsync();
            }
            catch
            {
                ViewBag.Conductores = new List<string>();
            }

            try
            {
                var rutas = await _context.Rutas
                    .Where(r => r.Origen.ToLower() != r.Destino.ToLower())
                    .OrderBy(r => r.Origen)
                    .ToListAsync();
                ViewBag.Rutas = new SelectList(rutas, "Id_Ruta", "NombreRuta");
            }
            catch
            {
                ViewBag.Rutas = new SelectList(new List<Ruta>(), "Id_Ruta", "NombreRuta");
            }

            return View(new Encomienda { Estado = "Registrado" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Registrar(Encomienda modelo, string? origenRuta, string? destinoRuta, string? tipoComprobante)
        {
            try
            {
                var emailActual2 = User.FindFirstValue(ClaimTypes.Email);
                var nombreActual2 = User.Identity?.Name;
                var usuarioPost = await _context.Usuarios
                    .FirstOrDefaultAsync(u => u.Email == emailActual2 || u.Name == nombreActual2);
                if (!string.IsNullOrWhiteSpace(usuarioPost?.AgenciaAsignada))
                {
                    origenRuta = usuarioPost.AgenciaAsignada;
                }
                ViewBag.OrigenFijo = usuarioPost?.AgenciaAsignada;

                if (!string.IsNullOrWhiteSpace(origenRuta) && !string.IsNullOrWhiteSpace(destinoRuta) && !origenRuta.Equals(destinoRuta, StringComparison.OrdinalIgnoreCase))
                {
                    var rutaMatch = await _context.Rutas.FirstOrDefaultAsync(r =>
                        r.Origen.ToLower() == origenRuta.Trim().ToLower() &&
                        r.Destino.ToLower() == destinoRuta.Trim().ToLower());

                    if (rutaMatch == null)
                    {
                        rutaMatch = new Ruta
                        {
                            Origen = origenRuta.Trim(),
                            Destino = destinoRuta.Trim(),
                            DuracionHoras = 2.0
                        };
                        _context.Rutas.Add(rutaMatch);
                        await _context.SaveChangesAsync();
                    }
                    modelo.Id_Ruta = rutaMatch.Id_Ruta;
                }

                ModelState.Remove("CodigoSeguimiento");
                ModelState.Remove("Estado");
                ModelState.Remove("ObjetoRuta");
                ModelState.Remove("UsuarioRegistro");

                if (!ModelState.IsValid)
                {
                    ViewBag.Lugares = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();
                    var rutas = await _context.Rutas
                        .Where(r => r.Origen.ToLower() != r.Destino.ToLower())
                        .OrderBy(r => r.Origen).ToListAsync();
                    ViewBag.Rutas = new SelectList(rutas, "Id_Ruta", "NombreRuta", modelo.Id_Ruta);
                    var countActual = await _context.Encomiendas.CountAsync();
                    ViewBag.SiguienteNumero = countActual + 1;
                    return View(modelo);
                }

                var totalEncomiendas = await _context.Encomiendas.CountAsync();
                int siguienteNumero = totalEncomiendas + 1;
                modelo.CodigoSeguimiento = $"ENC-{siguienteNumero:D4}";
                
                if (string.IsNullOrWhiteSpace(modelo.ClaveEnvio))
                {
                    modelo.ClaveEnvio = new Random().Next(1000, 9999).ToString();
                }

                if (string.IsNullOrWhiteSpace(modelo.MetodoPago))
                {
                    modelo.MetodoPago = "Efectivo";
                }

                string compTag = !string.IsNullOrWhiteSpace(tipoComprobante) ? tipoComprobante : (!string.IsNullOrWhiteSpace(modelo.RucRemitente) ? "Factura" : "Boleta");
                string obsOriginal = modelo.Observaciones ?? "";
                modelo.Observaciones = $"[COMPROBANTE:{compTag}] {obsOriginal}".Trim();

                modelo.FechaRegistro = DateTime.UtcNow.AddHours(-5);
                if (modelo.CantidadPaquetes < 1) modelo.CantidadPaquetes = 1;
                modelo.OficinaActual = !string.IsNullOrWhiteSpace(origenRuta)
                    ? origenRuta.Trim()
                    : usuarioPost?.AgenciaAsignada;

                var emailActual = User.FindFirstValue(ClaimTypes.Email);
                var nombreActual = User.Identity?.Name;
                var usuario = await _context.Usuarios
                    .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);
                if (usuario != null)
                    modelo.Id_Usuario = usuario.Id_Usuario;

                _context.Encomiendas.Add(modelo);
                await _context.SaveChangesAsync();

                TempData["Exito"] = $"¡Encomienda N° {siguienteNumero} registrada con éxito! Comprobante emitido: {compTag} ({modelo.NumeroComprobante}).";
                return RedirectToAction("Ticket", new { id = modelo.Id_Encomienda, nuevo = true });
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", "Error al registrar la encomienda: " + ex.Message);
                ViewBag.Lugares = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();
                var countActual = await _context.Encomiendas.CountAsync();
                ViewBag.SiguienteNumero = countActual + 1;
                try
                {
                    var rutas = await _context.Rutas
                        .Where(r => r.Origen.ToLower() != r.Destino.ToLower())
                        .OrderBy(r => r.Origen).ToListAsync();
                    ViewBag.Rutas = new SelectList(rutas, "Id_Ruta", "NombreRuta", modelo.Id_Ruta);
                }
                catch
                {
                    ViewBag.Rutas = new SelectList(new List<Ruta>(), "Id_Ruta", "NombreRuta");
                }
                return View(modelo);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Detalle(int id)
        {
            try
            {
                var enc = await _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .Include(e => e.UsuarioRegistro)
                    .FirstOrDefaultAsync(e => e.Id_Encomienda == id);

                if (enc == null) return NotFound();

                if (!User.IsInRole("Gerente"))
                {
                    var emailActual = User.FindFirstValue(ClaimTypes.Email);
                    var nombreActual = User.Identity?.Name;
                    var usuarioActual = await _context.Usuarios
                        .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);
                    if (!TieneAccesoAEncomienda(usuarioActual, enc))
                        return Forbid();
                }

                return View(enc);
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al cargar el detalle: " + ex.Message;
                return RedirectToAction("Index");
            }
        }

        [HttpGet]
        public async Task<IActionResult> Ticket(int id, string formato = "termal", bool nuevo = false)
        {
            try
            {
                var enc = await _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .Include(e => e.UsuarioRegistro)
                    .FirstOrDefaultAsync(e => e.Id_Encomienda == id);

                if (enc == null) return NotFound();

                ViewBag.Formato = formato;
                ViewBag.EsNuevo = nuevo;
                return View(enc);
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al generar comprobante: " + ex.Message;
                return RedirectToAction("Index");
            }
        }

        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            try
            {
                var enc = await _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .FirstOrDefaultAsync(e => e.Id_Encomienda == id);
                if (enc == null) return NotFound();

                if (enc.Estado != "Registrado")
                {
                    TempData["Error"] = "Solo se pueden editar encomiendas en estado 'Registrado'.";
                    return RedirectToAction("Detalle", new { id });
                }

                if (!User.IsInRole("Gerente"))
                {
                    var emailActual = User.FindFirstValue(ClaimTypes.Email);
                    var nombreActual = User.Identity?.Name;
                    var usuarioActual = await _context.Usuarios
                        .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);
                    if (!TieneAccesoAEncomienda(usuarioActual, enc))
                        return Forbid();
                }

                ViewBag.Lugares = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();
                try
                {
                    ViewBag.Conductores = await _context.Buses
                        .Where(b => !string.IsNullOrWhiteSpace(b.NombreConductor))
                        .Select(b => b.NombreConductor!)
                        .Distinct()
                        .ToListAsync();
                }
                catch
                {
                    ViewBag.Conductores = new List<string>();
                }
                var agenciaFijaEditar = await ObtenerAgenciaFijaUsuarioAsync();
                ViewBag.OrigenFijo = agenciaFijaEditar;
                var rutas = await _context.Rutas
                    .Where(r => r.Origen.ToLower() != r.Destino.ToLower())
                    .OrderBy(r => r.Origen).ToListAsync();
                ViewBag.Rutas = new SelectList(rutas, "Id_Ruta", "NombreRuta", enc.Id_Ruta);
                return View(enc);
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al cargar la encomienda: " + ex.Message;
                return RedirectToAction("Index");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Editar(int id, Encomienda modelo, string? origenRuta, string? destinoRuta)
        {
            if (id != modelo.Id_Encomienda)
                return BadRequest();

            try
            {
                var enc = await _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .FirstOrDefaultAsync(e => e.Id_Encomienda == id);
                if (enc == null) return NotFound();

                if (enc.Estado != "Registrado")
                {
                    TempData["Error"] = "Solo se pueden editar encomiendas en estado 'Registrado'.";
                    return RedirectToAction("Detalle", new { id });
                }

                var agenciaFijaEditarPost = await ObtenerAgenciaFijaUsuarioAsync();
                if (!string.IsNullOrWhiteSpace(agenciaFijaEditarPost))
                {
                    origenRuta = agenciaFijaEditarPost;
                }
                ViewBag.OrigenFijo = agenciaFijaEditarPost;

                if (!string.IsNullOrWhiteSpace(origenRuta) && !string.IsNullOrWhiteSpace(destinoRuta) && !origenRuta.Equals(destinoRuta, StringComparison.OrdinalIgnoreCase))
                {
                    var rutaMatch = await _context.Rutas.FirstOrDefaultAsync(r =>
                        r.Origen.ToLower() == origenRuta.Trim().ToLower() &&
                        r.Destino.ToLower() == destinoRuta.Trim().ToLower());

                    if (rutaMatch == null)
                    {
                        rutaMatch = new Ruta
                        {
                            Origen = origenRuta.Trim(),
                            Destino = destinoRuta.Trim(),
                            DuracionHoras = 2.0
                        };
                        _context.Rutas.Add(rutaMatch);
                        await _context.SaveChangesAsync();
                    }
                    enc.Id_Ruta = rutaMatch.Id_Ruta;
                }
                else if (modelo.Id_Ruta.HasValue)
                {
                    enc.Id_Ruta = modelo.Id_Ruta;
                }

                ModelState.Remove("CodigoSeguimiento");
                ModelState.Remove("Estado");
                ModelState.Remove("ObjetoRuta");
                ModelState.Remove("UsuarioRegistro");

                if (!ModelState.IsValid)
                {
                    ViewBag.Lugares = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();
                    var rutas = await _context.Rutas
                        .Where(r => r.Origen.ToLower() != r.Destino.ToLower())
                        .OrderBy(r => r.Origen).ToListAsync();
                    ViewBag.Rutas = new SelectList(rutas, "Id_Ruta", "NombreRuta", modelo.Id_Ruta);
                    return View(modelo);
                }

                enc.NombreRemitente      = modelo.NombreRemitente;
                enc.DniRemitente         = modelo.DniRemitente;
                enc.TelefonoRemitente    = modelo.TelefonoRemitente;
                enc.NombreDestinatario   = modelo.NombreDestinatario;
                enc.DniDestinatario      = modelo.DniDestinatario;
                enc.TelefonoDestinatario = modelo.TelefonoDestinatario;
                enc.Descripcion          = modelo.Descripcion;
                enc.PesoKg               = modelo.PesoKg;
                enc.CantidadPaquetes     = modelo.CantidadPaquetes < 1 ? 1 : modelo.CantidadPaquetes;
                enc.PrecioEnvio          = modelo.PrecioEnvio;
                enc.TurnoSalida          = modelo.TurnoSalida;
                enc.NombreConductor      = modelo.NombreConductor;
                enc.Observaciones        = modelo.Observaciones;

                await _context.SaveChangesAsync();

                TempData["Exito"] = "Encomienda actualizada correctamente.";
                return RedirectToAction("Detalle", new { id });
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", "Error al actualizar la encomienda: " + ex.Message);
                var rutas = await _context.Rutas
                    .Where(r => r.Origen.ToLower() != r.Destino.ToLower())
                    .OrderBy(r => r.Origen).ToListAsync();
                ViewBag.Rutas = new SelectList(rutas, "Id_Ruta", "NombreRuta", modelo.Id_Ruta);
                return View(modelo);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CambiarEstado(int id, string nuevoEstado)
        {
            try
            {
                var enc = await _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .FirstOrDefaultAsync(e => e.Id_Encomienda == id);
                if (enc == null) return NotFound();
                var estadosPermitidos = new[] { "Registrado", "En transito", "En oficina", "No reclamado", "Anulado" };
                if (nuevoEstado == "Entregado")
                {
                    TempData["Error"] = "Para entregar una encomienda debe escanear y validar el DNI del destinatario.";
                    return RedirectToAction("Entregar", new { codigo = enc.CodigoSeguimiento });
                }
                if (!estadosPermitidos.Contains(nuevoEstado))
                {
                    TempData["Error"] = "Estado no válido.";
                    return RedirectToAction("Detalle", new { id });
                }

                if (!User.IsInRole("Gerente"))
                {
                    var emailActual = User.FindFirstValue(ClaimTypes.Email);
                    var nombreActual = User.Identity?.Name;
                    var usuarioActual = await _context.Usuarios
                        .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);
                    if (!TieneAccesoAEncomienda(usuarioActual, enc))
                        return Forbid();
                }

                enc.Estado = nuevoEstado;
                await _context.SaveChangesAsync();

                TempData["Exito"] = $"Estado de {enc.CodigoSeguimiento} actualizado a '{nuevoEstado}'.";
                return RedirectToAction("Detalle", new { id });
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al cambiar estado: " + ex.Message;
                return RedirectToAction("Detalle", new { id });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarcarEntregada(int id, string? dniEscaneado)
        {
            var enc = await _context.Encomiendas
                .Include(e => e.ObjetoRuta)
                .FirstOrDefaultAsync(e => e.Id_Encomienda == id);
            if (enc == null) return NotFound();

            if (enc.Estado == "Anulado")
            {
                TempData["Error"] = "No se puede entregar una encomienda anulada.";
                return RedirectToAction("Detalle", new { id });
            }

            if (enc.Estado == "Entregado")
            {
                TempData["Error"] = "Esta encomienda ya fue entregada.";
                return RedirectToAction("Detalle", new { id });
            }

            string? agenciaFija = await ObtenerAgenciaFijaUsuarioAsync();
            if (!EsDestinoCorrectoParaOficina(enc, agenciaFija))
            {
                TempData["Error"] = $"DESTINO INCORRECTO: El paquete {enc.CodigoSeguimiento} tiene como destino '{enc.ObjetoRuta?.Destino}', no pertenece a la oficina '{agenciaFija}'.";
                return RedirectToAction("Detalle", new { id });
            }

            if (string.IsNullOrWhiteSpace(enc.DniDestinatario) && string.IsNullOrWhiteSpace(enc.RucDestinatario))
            {
                TempData["Error"] = "La encomienda no tiene un DNI/RUC de destinatario registrado. No se puede autorizar la entrega.";
                return RedirectToAction("Detalle", new { id });
            }

            if (!VerificarDocumentoEntrega(enc, dniEscaneado, out string docValidado))
            {
                TempData["Error"] = "DNI incorrecto: el documento escaneado o ingresado no coincide con el destinatario. Entrega denegada.";
                return RedirectToAction("Detalle", new { id });
            }

            enc.Estado = "Entregado";
            enc.FechaEntrega = DateTime.UtcNow.AddHours(-5);
            enc.DniEntregaValidado = docValidado;
            enc.UsuarioEntrega = User?.Identity?.Name ?? "Ventanilla";
            enc.CodigoConstanciaEntrega = $"ENT-{enc.FechaEntrega.Value:yyyyMMdd}-{enc.Id_Encomienda:D4}";
            if (!string.IsNullOrWhiteSpace(agenciaFija))
                enc.OficinaActual = agenciaFija;
            await _context.SaveChangesAsync();

            TempData["Exito"] = $"¡DNI CORRECTO! Entrega validada con DNI {docValidado} (Constancia {enc.CodigoConstanciaEntrega}).";
            return RedirectToAction("Detalle", new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Entregar(string? codigo = null, string? modo = "entrega")
        {
            ViewBag.Lugares = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();

            var emailActual = User.FindFirstValue(ClaimTypes.Email);
            var nombreActual = User.Identity?.Name;
            var usuarioActual = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);

            string agenciaUsuario = usuarioActual?.AgenciaAsignada?.Trim() ?? "";
            bool oficinaBloqueada = !User.IsInRole("Gerente") && !string.IsNullOrWhiteSpace(agenciaUsuario);

            ViewBag.AgenciaUsuario = agenciaUsuario;
            ViewBag.OficinaBloqueada = oficinaBloqueada;
            ViewBag.ModoInicial = string.Equals(modo, "oficina", StringComparison.OrdinalIgnoreCase) ? "oficina" : "entrega";
            ViewBag.CodigoInicial = codigo?.Trim() ?? "";

            var entregasQuery = _context.Encomiendas
                .Include(e => e.ObjetoRuta)
                .Where(e => e.Estado == "Entregado" && e.FechaEntrega != null);

            var recepcionesQuery = _context.Encomiendas
                .Include(e => e.ObjetoRuta)
                .Where(e => e.Estado == "En oficina" && e.FechaLlegadaOficina != null);

            if (oficinaBloqueada)
            {
                entregasQuery = entregasQuery.Where(e => e.OficinaActual == agenciaUsuario || (e.ObjetoRuta != null && e.ObjetoRuta.Destino == agenciaUsuario));
                recepcionesQuery = recepcionesQuery.Where(e => e.OficinaActual == agenciaUsuario);
            }

            ViewBag.EntregasRecientes = await entregasQuery
                .OrderByDescending(e => e.FechaEntrega)
                .Take(10)
                .ToListAsync();

            ViewBag.RecepcionesRecientes = await recepcionesQuery
                .OrderByDescending(e => e.FechaLlegadaOficina)
                .Take(10)
                .ToListAsync();

            return View("Entregar");
        }

        [HttpGet]
        public Task<IActionResult> RecepcionOficina(string? codigo = null)
            => Entregar(codigo, "oficina");

        [HttpGet]
        public async Task<IActionResult> ConstanciaEntrega(int id, string? formato = "a4", bool auto = false)
        {
            var enc = await _context.Encomiendas
                .Include(e => e.ObjetoRuta)
                .Include(e => e.UsuarioRegistro)
                .FirstOrDefaultAsync(e => e.Id_Encomienda == id);

            if (enc == null) return NotFound();

            if (enc.Estado != "Entregado")
            {
                TempData["Error"] = "La constancia de entrega solo está disponible para encomiendas ya entregadas.";
                return RedirectToAction("Detalle", new { id });
            }

            if (string.IsNullOrWhiteSpace(enc.CodigoConstanciaEntrega))
            {
                var fechaRef = enc.FechaEntrega ?? enc.FechaRegistro;
                enc.CodigoConstanciaEntrega = $"ENT-{fechaRef:yyyyMMdd}-{enc.Id_Encomienda:D4}";
            }

            ViewBag.Formato = string.Equals(formato, "termal", StringComparison.OrdinalIgnoreCase) ? "termal" : "a4";
            ViewBag.AutoImprimir = auto;
            return View("ConstanciaEntrega", enc);
        }

        [HttpGet]
        public async Task<IActionResult> BuscarParaEntrega(string? termino, string? oficina = null, string? origen = null)
        {
            string q = termino?.Trim() ?? string.Empty;
            string origenLimpio = origen?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(q) && string.IsNullOrWhiteSpace(origenLimpio))
                return Json(new { ok = false, mensaje = "Ingrese apellidos y nombres del destinatario, DNI, código o seleccione de dónde viene el paquete." });

            string qLower = q.ToLower();
            string qUpper = q.ToUpperInvariant();

            string? agenciaFija = await ObtenerAgenciaFijaUsuarioAsync();
            string? oficinaEfectiva = agenciaFija ?? (string.IsNullOrWhiteSpace(oficina) ? null : oficina.Trim());

            var resultados = new List<Encomienda>();

            if (!string.IsNullOrWhiteSpace(q))
            {
                var exacto = await BuscarEncomiendaPorCodigoAsync(q);
                if (exacto != null)
                {
                    resultados.Add(exacto);
                }
                else
                {
                    resultados = await _context.Encomiendas
                        .Include(e => e.ObjetoRuta)
                        .Include(e => e.UsuarioRegistro)
                        .Where(e =>
                            e.NombreDestinatario.ToLower().Contains(qLower) ||
                            e.NombreRemitente.ToLower().Contains(qLower) ||
                            e.CodigoSeguimiento.ToUpper().Contains(qUpper) ||
                            (e.DniDestinatario != null && e.DniDestinatario.Contains(q)))
                        .OrderByDescending(e => e.FechaRegistro)
                        .Take(35)
                        .ToListAsync();
                }
            }
            else
            {
                var query = _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .Include(e => e.UsuarioRegistro)
                    .Where(e => e.ObjetoRuta != null && e.ObjetoRuta.Origen.ToLower() == origenLimpio.ToLower());

                if (!string.IsNullOrWhiteSpace(oficinaEfectiva))
                {
                    string ofLower = oficinaEfectiva.ToLower();
                    query = query.Where(e => e.ObjetoRuta != null && e.ObjetoRuta.Destino.ToLower() == ofLower);
                }

                resultados = await query
                    .OrderByDescending(e => e.Estado == "En oficina")
                    .ThenByDescending(e => e.FechaRegistro)
                    .Take(30)
                    .ToListAsync();
            }

            if (!string.IsNullOrWhiteSpace(origenLimpio) && resultados.Any())
            {
                resultados = resultados
                    .Where(e => e.ObjetoRuta != null &&
                                string.Equals(e.ObjetoRuta.Origen?.Trim(), origenLimpio, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            if (!resultados.Any())
            {
                string msgNoEncontrado = !string.IsNullOrWhiteSpace(origenLimpio)
                    ? (!string.IsNullOrWhiteSpace(q)
                        ? $"No se encontraron encomiendas para '{q}' provenientes de '{origenLimpio}'."
                        : $"No se encontraron encomiendas provenientes de '{origenLimpio}'.")
                    : $"No se encontraron encomiendas para '{q}'.";
                return Json(new { ok = false, mensaje = msgNoEncontrado });
            }

            var items = resultados.Select(enc =>
            {
                bool destinoCorrecto = EsDestinoCorrectoParaOficina(enc, oficinaEfectiva);
                string origen = enc.ObjetoRuta?.Origen ?? enc.OficinaActual ?? "Origen";
                string destino = enc.ObjetoRuta?.Destino ?? "Destino";

                string ubicacion;
                string ubicacionTexto;
                bool puedeEntregar = false;

                if (enc.Estado == "Anulado")
                {
                    ubicacion = "ANULADO";
                    ubicacionTexto = "Encomienda anulada";
                }
                else if (enc.Estado == "Entregado")
                {
                    ubicacion = "ENTREGADO";
                    ubicacionTexto = $"Ya fue entregada el {enc.FechaEntrega:dd/MM/yyyy HH:mm} (DNI {enc.DniEntregaValidado ?? enc.DniDestinatario ?? "-"})";
                }
                else if (!destinoCorrecto)
                {
                    ubicacion = "DESTINO_INCORRECTO";
                    ubicacionTexto = $"Destino incorrecto: va dirigida a {destino}, NO a {oficinaEfectiva}";
                }
                else if (enc.Estado == "En oficina")
                {
                    ubicacion = "EN_DESTINO";
                    ubicacionTexto = $"En oficina destino ({enc.OficinaActual ?? destino}) — Lista para entrega con DNI";
                    puedeEntregar = !string.IsNullOrWhiteSpace(enc.DniDestinatario) || !string.IsNullOrWhiteSpace(enc.RucDestinatario);
                }
                else if (enc.Estado == "En transito")
                {
                    ubicacion = "EN_TRANSITO";
                    ubicacionTexto = $"En tránsito ({origen} → {destino}) — Aún no escaneada en oficina destino";
                }
                else
                {
                    ubicacion = "EN_ORIGEN";
                    ubicacionTexto = $"En oficina de origen ({origen}) — Pendiente de viaje y llegada a destino";
                }

                return new
                {
                    ubicacion,
                    ubicacionTexto,
                    destinoCorrecto,
                    puedeEntregar,
                    encomienda = MapearEncomiendaJson(enc)
                };
            }).ToList();

            return Json(new { ok = true, oficinaEvaluada = oficinaEfectiva ?? "", items });
        }

        [HttpGet]
        public async Task<IActionResult> BuscarPorCodigoBarras(string codigo, string? oficina = null)
        {
            if (string.IsNullOrWhiteSpace(codigo))
                return Json(new { ok = false, mensaje = "Escanee o ingrese el código de barras de la boleta." });

            var enc = await BuscarEncomiendaPorCodigoAsync(codigo);
            if (enc == null)
                return Json(new { ok = false, mensaje = $"No se encontró ninguna encomienda con el código '{codigo.Trim()}'." });

            string? agenciaFija = await ObtenerAgenciaFijaUsuarioAsync();
            string? oficinaEfectiva = agenciaFija ?? (string.IsNullOrWhiteSpace(oficina) ? null : oficina.Trim());
            bool destinoCorrecto = EsDestinoCorrectoParaOficina(enc, oficinaEfectiva);

            string mensajeDestino = destinoCorrecto
                ? string.Empty
                : $"DESTINO INCORRECTO: Este paquete tiene como destino '{enc.ObjetoRuta?.Destino}', NO pertenece a la oficina '{oficinaEfectiva}'.";

            return Json(new
            {
                ok = true,
                destinoCorrecto,
                oficinaEvaluada = oficinaEfectiva ?? "",
                mensajeDestino,
                encomienda = MapearEncomiendaJson(enc)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EntregarConDni(string codigo, string dniEscaneado, string? oficinaEntrega = null, string? evidenciaFoto = null)
        {
            if (string.IsNullOrWhiteSpace(codigo))
                return Json(new { ok = false, motivo = "CODIGO_VACIO", mensaje = "Debe escanear primero el código de barras de la encomienda." });

            if (string.IsNullOrWhiteSpace(dniEscaneado))
                return Json(new { ok = false, motivo = "DNI_VACIO", mensaje = "Debe escanear el DNI del destinatario para realizar la entrega." });

            var enc = await BuscarEncomiendaPorCodigoAsync(codigo);
            if (enc == null)
                return Json(new { ok = false, motivo = "NO_ENCONTRADO", mensaje = $"No se encontró la encomienda '{codigo.Trim()}'." });

            if (enc.Estado == "Anulado")
                return Json(new { ok = false, motivo = "ANULADO", mensaje = $"La encomienda {enc.CodigoSeguimiento} está ANULADA. No se puede entregar.", encomienda = MapearEncomiendaJson(enc) });

            if (enc.Estado == "Entregado")
                return Json(new
                {
                    ok = false,
                    motivo = "YA_ENTREGADO",
                    mensaje = $"YA FUE ENTREGADA: Esta encomienda ({enc.CodigoSeguimiento}) fue entregada el {enc.FechaEntrega:dd/MM/yyyy HH:mm} con DNI {enc.DniEntregaValidado ?? enc.DniDestinatario ?? "-"} (Constancia: {enc.CodigoConstanciaEntrega ?? $"ENT-{enc.Id_Encomienda:D4}"}).",
                    encomienda = MapearEncomiendaJson(enc)
                });

            string? agenciaFija = await ObtenerAgenciaFijaUsuarioAsync();
            string? oficinaEfectiva = agenciaFija ?? (string.IsNullOrWhiteSpace(oficinaEntrega) ? null : oficinaEntrega.Trim());
            if (!EsDestinoCorrectoParaOficina(enc, oficinaEfectiva))
            {
                return Json(new
                {
                    ok = false,
                    motivo = "DESTINO_INCORRECTO",
                    mensaje = $"ORIGEN / DESTINO INCORRECTO DE ENCOMIENDA: El paquete {enc.CodigoSeguimiento} (Ruta: {enc.ObjetoRuta?.Origen ?? "-"} → {enc.ObjetoRuta?.Destino ?? "-"}) NO corresponde a la oficina '{oficinaEfectiva}'.",
                    encomienda = MapearEncomiendaJson(enc)
                });
            }

            if (enc.Estado != "En oficina")
            {
                string estadoTexto = enc.Estado == "Registrado"
                    ? $"EN ORIGEN ({enc.ObjetoRuta?.Origen ?? enc.OficinaActual ?? "Origen"})"
                    : "EN TRÁNSITO";

                return Json(new
                {
                    ok = false,
                    motivo = "NO_EN_OFICINA",
                    mensaje = $"El paquete {enc.CodigoSeguimiento} todavía figura {estadoTexto}. Primero debe escanear su llegada en 'Recepción en Oficina' para confirmar que está en destino.",
                    encomienda = MapearEncomiendaJson(enc)
                });
            }

            if (string.IsNullOrWhiteSpace(enc.DniDestinatario) && string.IsNullOrWhiteSpace(enc.RucDestinatario))
                return Json(new { ok = false, motivo = "SIN_DNI_REGISTRADO", mensaje = $"La encomienda {enc.CodigoSeguimiento} no tiene un DNI/RUC de destinatario registrado. Entrega bloqueada.", encomienda = MapearEncomiendaJson(enc) });

            if (!VerificarDocumentoEntrega(enc, dniEscaneado, out string docValidado))
            {
                string dniLeido = ExtraerDocumentoDeEscaneo(dniEscaneado);
                string detalleLeido = !string.IsNullOrWhiteSpace(dniLeido) ? $" ({dniLeido})" : "";
                return Json(new
                {
                    ok = false,
                    motivo = "DNI_INCORRECTO",
                    dniLeido,
                    mensaje = $"DNI INCORRECTO: El documento escaneado{detalleLeido} NO pertenece al destinatario ({enc.NombreDestinatario}). Entrega BLOQUEADA.",
                    encomienda = MapearEncomiendaJson(enc)
                });
            }

            enc.Estado = "Entregado";
            enc.FechaEntrega = DateTime.UtcNow.AddHours(-5);
            enc.DniEntregaValidado = docValidado;
            enc.UsuarioEntrega = User?.Identity?.Name ?? "Ventanilla";
            enc.CodigoConstanciaEntrega = $"ENT-{enc.FechaEntrega.Value:yyyyMMdd}-{enc.Id_Encomienda:D4}";
            if (!string.IsNullOrWhiteSpace(evidenciaFoto) &&
                evidenciaFoto.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) &&
                evidenciaFoto.Length <= 450000)
            {
                enc.EvidenciaEntregaFoto = evidenciaFoto;
            }
            if (!string.IsNullOrWhiteSpace(oficinaEfectiva))
                enc.OficinaActual = oficinaEfectiva;

            await _context.SaveChangesAsync();

            return Json(new
            {
                ok = true,
                mensaje = $"¡DNI CORRECTO! Entrega registrada (Constancia {enc.CodigoConstanciaEntrega}): {enc.CodigoSeguimiento} ({(enc.CantidadPaquetes < 1 ? 1 : enc.CantidadPaquetes)} paq.) entregado a {enc.NombreDestinatario} (DNI {docValidado}).",
                encomienda = MapearEncomiendaJson(enc)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RegistrarLlegadaOficina(string codigo, string oficina, string? origenEsperado = null)
        {
            if (string.IsNullOrWhiteSpace(codigo))
                return Json(new { ok = false, motivo = "CODIGO_VACIO", mensaje = "Escanee o ingrese el código de barras de la boleta." });

            string? agenciaFija = await ObtenerAgenciaFijaUsuarioAsync();
            string oficinaLimpia = agenciaFija ?? (oficina?.Trim() ?? string.Empty);

            if (string.IsNullOrWhiteSpace(oficinaLimpia))
                return Json(new { ok = false, motivo = "OFICINA_VACIA", mensaje = "Seleccione la oficina donde se está escaneando el paquete." });

            var enc = await BuscarEncomiendaPorCodigoAsync(codigo);
            if (enc == null)
                return Json(new { ok = false, motivo = "NO_ENCONTRADO", mensaje = $"No se encontró ninguna boleta o encomienda con el código '{codigo.Trim()}'." });

            if (enc.Estado == "Anulado")
                return Json(new { ok = false, motivo = "ANULADO", mensaje = $"La encomienda {enc.CodigoSeguimiento} está ANULADA.", encomienda = MapearEncomiendaJson(enc) });

            if (enc.Estado == "Entregado")
                return Json(new { ok = false, motivo = "YA_ENTREGADO", mensaje = $"La encomienda {enc.CodigoSeguimiento} ya fue ENTREGADA anteriormente.", encomienda = MapearEncomiendaJson(enc) });

            if (!EsDestinoCorrectoParaOficina(enc, oficinaLimpia))
            {
                return Json(new
                {
                    ok = false,
                    motivo = "DESTINO_INCORRECTO",
                    esDestinoFinal = false,
                    mensaje = $"ORIGEN / DESTINO INCORRECTO DE ENCOMIENDA: El paquete {enc.CodigoSeguimiento} (Ruta: {enc.ObjetoRuta?.Origen ?? "-"} → {enc.ObjetoRuta?.Destino ?? "-"}) NO corresponde a la oficina '{oficinaLimpia}'.",
                    encomienda = MapearEncomiendaJson(enc)
                });
            }

            if (enc.Estado == "En oficina")
            {
                string fechaReg = enc.FechaLlegadaOficina.HasValue
                    ? $" el {enc.FechaLlegadaOficina.Value:dd/MM/yyyy HH:mm}"
                    : "";
                return Json(new
                {
                    ok = false,
                    motivo = "YA_REGISTRADO_OFICINA",
                    esDestinoFinal = true,
                    mensaje = $"YA REGISTRADO: El paquete {enc.CodigoSeguimiento} ya fue registrado en oficina {enc.OficinaActual ?? oficinaLimpia}{fechaReg}. Solo se registra una vez.",
                    encomienda = MapearEncomiendaJson(enc)
                });
            }

            if (!string.IsNullOrWhiteSpace(origenEsperado) &&
                !string.IsNullOrWhiteSpace(enc.ObjetoRuta?.Origen) &&
                !string.Equals(enc.ObjetoRuta.Origen.Trim(), origenEsperado.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return Json(new
                {
                    ok = false,
                    motivo = "ORIGEN_INCORRECTO",
                    esDestinoFinal = false,
                    mensaje = $"ORIGEN INCORRECTO DE ENCOMIENDA: El paquete {enc.CodigoSeguimiento} viene de '{enc.ObjetoRuta.Origen}', NO de '{origenEsperado.Trim()}'.",
                    encomienda = MapearEncomiendaJson(enc)
                });
            }

            enc.OficinaActual = oficinaLimpia;
            enc.FechaLlegadaOficina = DateTime.UtcNow.AddHours(-5);
            enc.Estado = "En oficina";

            await _context.SaveChangesAsync();

            return Json(new
            {
                ok = true,
                esDestinoFinal = true,
                mensaje = $"Registrado automáticamente: {enc.CodigoSeguimiento} (Viene de {enc.ObjetoRuta?.Origen ?? "-"} → {oficinaLimpia}, {(enc.CantidadPaquetes < 1 ? 1 : enc.CantidadPaquetes)} paq.). Listo para entrega.",
                encomienda = MapearEncomiendaJson(enc)
            });
        }

        public static bool EsDestinoCorrectoParaOficina(Encomienda enc, string? oficina)
        {
            if (enc == null || string.IsNullOrWhiteSpace(oficina) || string.IsNullOrWhiteSpace(enc.ObjetoRuta?.Destino))
                return true;

            return string.Equals(enc.ObjetoRuta.Destino.Trim(), oficina.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private async Task<string?> ObtenerAgenciaFijaUsuarioAsync()
        {
            if (User == null || User.Identity?.IsAuthenticated != true || User.IsInRole("Gerente"))
                return null;

            var emailActual = User.FindFirstValue(ClaimTypes.Email);
            var nombreActual = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(emailActual) && string.IsNullOrWhiteSpace(nombreActual))
                return null;

            var usuarioActual = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Email == emailActual || u.Name == nombreActual);

            return string.IsNullOrWhiteSpace(usuarioActual?.AgenciaAsignada)
                ? null
                : usuarioActual.AgenciaAsignada.Trim();
        }

        public static string ExtraerDocumentoDeEscaneo(string? codigoEscaneado)
        {
            if (string.IsNullOrWhiteSpace(codigoEscaneado))
                return string.Empty;

            string limpio = codigoEscaneado.Trim().Trim('*');

            if (Regex.IsMatch(limpio, @"^[A-Za-z0-9]{6,15}$") && !limpio.StartsWith("NI", StringComparison.OrdinalIgnoreCase) && !limpio.StartsWith("PER", StringComparison.OrdinalIgnoreCase))
                return limpio;

            var matchReniec = Regex.Match(limpio, @"(?:I<PER|PER|NI)(\d{8})", RegexOptions.IgnoreCase);
            if (matchReniec.Success)
                return matchReniec.Groups[1].Value;

            var tokens = limpio.Split(new[] { '|', ';', ',', '\t', '\r', '\n', ' ', ':', '/', '<' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                string t = token.Trim().Trim('*');
                if (Regex.IsMatch(t, @"^\d{8}$") || Regex.IsMatch(t, @"^\d{11}$"))
                    return t;
            }

            var match11 = Regex.Match(limpio, @"(?<!\d)(\d{11})(?!\d)");
            if (match11.Success)
                return match11.Groups[1].Value;

            var match8 = Regex.Match(limpio, @"(?<!\d)(\d{8})(?!\d)");
            if (match8.Success)
                return match8.Groups[1].Value;

            return limpio;
        }

        public static bool VerificarDocumentoEntrega(Encomienda enc, string? codigoEscaneado, out string documentoNormalizado)
        {
            documentoNormalizado = string.Empty;
            if (enc == null || string.IsNullOrWhiteSpace(codigoEscaneado))
                return false;

            string esperado = !string.IsNullOrWhiteSpace(enc.DniDestinatario)
                ? enc.DniDestinatario.Trim()
                : (enc.RucDestinatario?.Trim() ?? string.Empty);

            if (string.IsNullOrWhiteSpace(esperado) || esperado.Length < 6)
                return false;

            string extraido = ExtraerDocumentoDeEscaneo(codigoEscaneado);
            if (string.IsNullOrWhiteSpace(extraido))
                return false;

            if (string.Equals(extraido, esperado, StringComparison.OrdinalIgnoreCase))
            {
                documentoNormalizado = esperado;
                return true;
            }

            return false;
        }

        private static bool TieneAccesoAEncomienda(Usuario? usuarioActual, Encomienda enc)
        {
            if (usuarioActual == null || !enc.Id_Usuario.HasValue)
                return true;

            if (enc.Id_Usuario == usuarioActual.Id_Usuario)
                return true;

            if (string.IsNullOrWhiteSpace(usuarioActual.AgenciaAsignada))
                return false;

            return string.Equals(enc.OficinaActual, usuarioActual.AgenciaAsignada, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(enc.ObjetoRuta?.Destino, usuarioActual.AgenciaAsignada, StringComparison.OrdinalIgnoreCase);
        }

        private async Task<Encomienda?> BuscarEncomiendaPorCodigoAsync(string codigo)
        {
            string c = codigo.Trim().Trim('*').ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(c))
                return null;

            var matchComprobante = Regex.Match(c, @"^(B001|F001|TCK1)-(\d+)$");
            if (matchComprobante.Success && int.TryParse(matchComprobante.Groups[2].Value, out int idComprobante))
            {
                var candidato = await _context.Encomiendas
                    .Include(e => e.ObjetoRuta)
                    .FirstOrDefaultAsync(e => e.Id_Encomienda == idComprobante);

                if (candidato != null && candidato.NumeroComprobante.Equals(c, StringComparison.OrdinalIgnoreCase))
                    return candidato;
            }

            return await _context.Encomiendas
                .Include(e => e.ObjetoRuta)
                .FirstOrDefaultAsync(e => e.CodigoSeguimiento.ToUpper() == c);
        }

        private static object MapearEncomiendaJson(Encomienda enc)
        {
            string docRaw = !string.IsNullOrWhiteSpace(enc.DniDestinatario)
                ? enc.DniDestinatario.Trim()
                : (enc.RucDestinatario?.Trim() ?? "");

            string dniEnmascarado = docRaw.Length > 4
                ? new string('*', docRaw.Length - 4) + docRaw.Substring(docRaw.Length - 4)
                : (string.IsNullOrEmpty(docRaw) ? "No registrado" : docRaw);

            return new
            {
                id = enc.Id_Encomienda,
                codigoSeguimiento = enc.CodigoSeguimiento,
                numeroComprobante = enc.NumeroComprobante,
                tipoComprobante = enc.TipoComprobante,
                estado = enc.Estado,
                oficinaActual = enc.OficinaActual ?? "-",
                fechaLlegadaOficina = enc.FechaLlegadaOficina?.ToString("dd/MM/yyyy HH:mm"),
                nombreRemitente = enc.NombreRemitente,
                nombreDestinatario = enc.NombreDestinatario,
                tieneDniRegistrado = !string.IsNullOrEmpty(docRaw),
                dniEnmascarado,
                dniEntregaValidado = enc.DniEntregaValidado,
                usuarioEntrega = enc.UsuarioEntrega ?? "",
                codigoConstanciaEntrega = enc.CodigoConstanciaEntrega ?? (enc.Estado == "Entregado" ? $"ENT-{(enc.FechaEntrega ?? enc.FechaRegistro):yyyyMMdd}-{enc.Id_Encomienda:D4}" : ""),
                tieneEvidenciaFoto = !string.IsNullOrWhiteSpace(enc.EvidenciaEntregaFoto),
                evidenciaFoto = enc.EvidenciaEntregaFoto ?? "",
                constanciaUrl = $"/Encomienda/ConstanciaEntrega/{enc.Id_Encomienda}",
                descripcion = enc.Descripcion,
                cantidadPaquetes = enc.CantidadPaquetes < 1 ? 1 : enc.CantidadPaquetes,
                pesoKg = enc.PesoKg,
                precioEnvio = enc.PrecioEnvio,
                ruta = enc.ObjetoRuta != null ? $"{enc.ObjetoRuta.Origen} → {enc.ObjetoRuta.Destino}" : "-",
                origen = enc.ObjetoRuta?.Origen ?? "",
                destino = enc.ObjetoRuta?.Destino ?? "",
                claveEnvio = enc.ClaveEnvio ?? "",
                fechaRegistro = enc.FechaRegistro.ToString("dd/MM/yyyy HH:mm"),
                fechaEntrega = enc.FechaEntrega?.ToString("dd/MM/yyyy HH:mm")
            };
        }

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Rastrear(string? codigo)
        {
            Encomienda? enc = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(codigo))
                {
                    enc = await _context.Encomiendas
                        .Include(e => e.ObjetoRuta)
                        .FirstOrDefaultAsync(e => e.CodigoSeguimiento.ToUpper() == codigo.Trim().ToUpper());

                    if (enc == null)
                        TempData["ErrorRastreo"] = $"No se encontró ninguna encomienda con el código '{codigo}'.";
                }
            }
            catch (Exception ex)
            {
                TempData["ErrorRastreo"] = "Ocurrió un error al buscar: " + ex.Message;
            }

            ViewBag.CodigoBuscado = codigo;
            return View(enc);
        }

        [HttpGet]
        public async Task<IActionResult> ManifiestoTurno(int? viajeId, string? origen, string? destino, DateTime? fecha, string? hora)
        {
            try
            {
                var lugaresOrdenados = GeneradorViajesService.LugaresOficiales.OrderBy(l => l).ToList();
                ViewBag.Lugares = lugaresOrdenados;

                string? agenciaFijaManifiesto = await ObtenerAgenciaFijaUsuarioAsync();
                ViewBag.OrigenFijo = agenciaFijaManifiesto;

                Viaje? viaje = null;
                DateTime fechaFiltro = (fecha ?? DateTime.Today).Date;
                string horaFiltro = string.IsNullOrWhiteSpace(hora) ? "08:00" : hora.Trim();
                string origenFiltro = !string.IsNullOrWhiteSpace(agenciaFijaManifiesto)
                    ? agenciaFijaManifiesto
                    : (string.IsNullOrWhiteSpace(origen) ? "Chota" : origen.Trim());

                string destinoDefault = origenFiltro.Equals("Cajamarca", StringComparison.OrdinalIgnoreCase)
                    ? "Chota"
                    : "Cajamarca";
                string destinoFiltro = string.IsNullOrWhiteSpace(destino) ? destinoDefault : destino.Trim();
                if (destinoFiltro.Equals(origenFiltro, StringComparison.OrdinalIgnoreCase))
                {
                    destinoFiltro = lugaresOrdenados.FirstOrDefault(l => !l.Equals(origenFiltro, StringComparison.OrdinalIgnoreCase)) ?? destinoDefault;
                }

                if (viajeId.HasValue && viajeId.Value > 0)
                {
                    viaje = await _context.Viajes
                        .Include(v => v.ObjetoRuta)
                        .Include(v => v.ObjetoBus)
                        .FirstOrDefaultAsync(v => v.Id_Viaje == viajeId.Value);

                    if (viaje != null)
                    {
                        fechaFiltro = viaje.FechaHoraSalida.Date;
                        horaFiltro = viaje.FechaHoraSalida.ToString("HH:mm");
                        if (viaje.ObjetoRuta != null)
                        {
                            origenFiltro = viaje.ObjetoRuta.Origen;
                            destinoFiltro = viaje.ObjetoRuta.Destino;
                        }
                    }
                }
                else
                {
                    var viajesEncontrados = await _context.Viajes
                        .Include(v => v.ObjetoRuta)
                        .Include(v => v.ObjetoBus)
                        .Where(v => v.FechaHoraSalida.Date == fechaFiltro &&
                                    v.ObjetoRuta != null &&
                                    v.ObjetoRuta.Origen.ToLower() == origenFiltro.ToLower() &&
                                    v.ObjetoRuta.Destino.ToLower() == destinoFiltro.ToLower())
                        .ToListAsync();

                    viaje = viajesEncontrados.FirstOrDefault(v => v.FechaHoraSalida.ToString("HH:mm") == horaFiltro)
                            ?? viajesEncontrados.FirstOrDefault();
                }

                var query = _context.Encomiendas
                    .Include(e => e.UsuarioRegistro)
                    .Include(e => e.ObjetoRuta)
                    .AsQueryable();

                query = query.Where(e => e.FechaRegistro.Date == fechaFiltro);

                if (!string.IsNullOrWhiteSpace(horaFiltro))
                {
                    query = query.Where(e => e.TurnoSalida == horaFiltro);
                }

                if (!string.IsNullOrWhiteSpace(origenFiltro) && !string.IsNullOrWhiteSpace(destinoFiltro))
                {
                    query = query.Where(e => e.ObjetoRuta != null &&
                                             e.ObjetoRuta.Origen.ToLower() == origenFiltro.ToLower() &&
                                             e.ObjetoRuta.Destino.ToLower() == destinoFiltro.ToLower());
                }

                var encomiendas = await query.OrderBy(e => e.Id_Encomienda).ToListAsync();

                ViewBag.Viaje = viaje;
                ViewBag.FechaFiltro = fechaFiltro;
                ViewBag.HoraFiltro = horaFiltro;
                ViewBag.OrigenFiltro = origenFiltro;
                ViewBag.DestinoFiltro = destinoFiltro;

                return View(encomiendas);
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Ocurrió un error al cargar el manifiesto de encomiendas: " + ex.Message;
                return RedirectToAction("Index");
            }
        }
    
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ActualizarConductorManifiesto(int? viajeId, string origen, string destino, string fecha, string hora, string nombreConductor)
        {
            try
            {
                DateTime dtFecha = DateTime.TryParse(fecha, out var f) ? f.Date : DateTime.Today;
                Viaje? viaje = null;

                if (viajeId.HasValue && viajeId.Value > 0)
                {
                    viaje = await _context.Viajes.FindAsync(viajeId.Value);
                }

                if (viaje == null)
                {
                    var ruta = await _context.Rutas.FirstOrDefaultAsync(r => r.Origen.ToLower() == origen.ToLower() && r.Destino.ToLower() == destino.ToLower());
                    if (ruta != null)
                    {
                        var viajesExistentes = await _context.Viajes
                            .Where(v => v.Id_Ruta == ruta.Id_Ruta && v.FechaHoraSalida.Date == dtFecha)
                            .ToListAsync();
                        viaje = viajesExistentes.FirstOrDefault(v => v.FechaHoraSalida.ToString("HH:mm") == hora);

                        if (viaje == null)
                        {
                            DateTime horaDt;
                            DateTime fechaHora = DateTime.TryParse(hora, out horaDt)
                                ? dtFecha.Add(horaDt.TimeOfDay)
                                : dtFecha.AddHours(8);

                            viaje = new Viaje
                            {
                                Id_Ruta = ruta.Id_Ruta,
                                FechaHoraSalida = fechaHora,
                                Precio = 30.00m,
                                Estado = "Programado"
                            };
                            _context.Viajes.Add(viaje);
                        }
                    }
                }

                if (viaje != null)
                {
                    viaje.NombreConductor = string.IsNullOrWhiteSpace(nombreConductor) ? null : nombreConductor.Trim().ToUpper();
                    await _context.SaveChangesAsync();
                    viajeId = viaje.Id_Viaje;
                    TempData["Exito"] = $"¡Conductor actualizado: {viaje.NombreConductor ?? "Sin asignar"}!";
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al actualizar conductor: " + ex.Message;
            }

            return RedirectToAction("ManifiestoTurno", new { viajeId, origen, destino, fecha, hora });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ActualizarPlacaManifiesto(int? viajeId, string origen, string destino, string fecha, string hora, string? placaVehiculo)
        {
            try
            {
                DateTime dtFecha = DateTime.TryParse(fecha, out var f) ? f.Date : DateTime.Today;
                Viaje? viaje = null;

                if (viajeId.HasValue && viajeId.Value > 0)
                {
                    viaje = await _context.Viajes.FindAsync(viajeId.Value);
                }

                if (viaje == null)
                {
                    var ruta = await _context.Rutas.FirstOrDefaultAsync(r => r.Origen.ToLower() == origen.ToLower() && r.Destino.ToLower() == destino.ToLower());
                    if (ruta != null)
                    {
                        var viajesExistentes = await _context.Viajes
                            .Where(v => v.Id_Ruta == ruta.Id_Ruta && v.FechaHoraSalida.Date == dtFecha)
                            .ToListAsync();
                        viaje = viajesExistentes.FirstOrDefault(v => v.FechaHoraSalida.ToString("HH:mm") == hora);

                        if (viaje == null)
                        {
                            DateTime horaDt;
                            DateTime fechaHora = DateTime.TryParse(hora, out horaDt)
                                ? dtFecha.Add(horaDt.TimeOfDay)
                                : dtFecha.AddHours(8);

                            viaje = new Viaje
                            {
                                Id_Ruta = ruta.Id_Ruta,
                                FechaHoraSalida = fechaHora,
                                Precio = 30.00m,
                                Estado = "Programado"
                            };
                            _context.Viajes.Add(viaje);
                        }
                    }
                }

                if (viaje != null)
                {
                    var placa = placaVehiculo?.Trim().ToUpper();
                    viaje.PlacaVehiculo = string.IsNullOrWhiteSpace(placa) ? null : placa;
                    await _context.SaveChangesAsync();
                    viajeId = viaje.Id_Viaje;
                    TempData["Exito"] = string.IsNullOrWhiteSpace(viaje.PlacaVehiculo)
                        ? "Placa del vehículo eliminada."
                        : $"¡Placa registrada: {viaje.PlacaVehiculo}!";
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al actualizar placa: " + ex.Message;
            }

            return RedirectToAction("ManifiestoTurno", new { viajeId, origen, destino, fecha, hora });
        }

    }
}
