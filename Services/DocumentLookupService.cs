using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SistemaChotaExpress.Data;
using SistemaChotaExpress.Models;

namespace SistemaChotaExpress.Services
{
    public interface IDocumentLookupService
    {
        Task<LookupResult> LookupDocumentAsync(string tipoDocumento, string numeroDocumento);
    }

    public class LookupResult
    {
        public bool Success { get; set; }
        public string NombreCompleto { get; set; } = string.Empty;
        public string Documento { get; set; } = string.Empty;
        public string TipoDocumento { get; set; } = string.Empty;
        public string Direccion { get; set; } = string.Empty;
        public string Mensaje { get; set; } = string.Empty;
    }

    public class DocumentLookupService : IDocumentLookupService
    {
        private readonly HttpClient _httpClient;
        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;

        public DocumentLookupService(AppDbContext context, IConfiguration configuration)
        {
            _context = context;
            _configuration = configuration;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        }

        public async Task<LookupResult> LookupDocumentAsync(string tipoDocumento, string numeroDocumento)
        {
            if (string.IsNullOrWhiteSpace(numeroDocumento))
            {
                return new LookupResult { Success = false, Mensaje = "El número de documento está vacío." };
            }

            tipoDocumento = tipoDocumento.ToUpper().Trim();
            if (tipoDocumento == "C. EXTRANJERÍA" || tipoDocumento == "C. EXTRANJERIA" || tipoDocumento == "CARNET_EXTRANJERIA" || tipoDocumento == "CARNET DE EXTRANJERIA" || tipoDocumento == "CARNET DE EXTRANJERÍA")
            {
                tipoDocumento = "CE";
            }
            numeroDocumento = numeroDocumento.Trim();

            if (tipoDocumento == "DNI" && numeroDocumento.Length == 9)
            {
                tipoDocumento = "CE";
            }

            if (tipoDocumento == "DNI" && numeroDocumento.Length != 8)
            {
                return new LookupResult { Success = false, Mensaje = "El DNI debe contener exactamente 8 dígitos numéricos." };
            }
            if (tipoDocumento == "RUC" && numeroDocumento.Length != 11)
            {
                return new LookupResult { Success = false, Mensaje = "El RUC debe contener exactamente 11 dígitos numéricos." };
            }
            if (tipoDocumento == "CE" && (numeroDocumento.Length < 8 || numeroDocumento.Length > 12))
            {
                return new LookupResult { Success = false, Mensaje = "El Carnet de Extranjería debe tener entre 8 y 12 caracteres." };
            }

            string? tokenJsonPe = _configuration["DocumentLookup:JsonPeToken"];
            string? tokenDecolecta = _configuration["DocumentLookup:DecolectaToken"];
            string? tokenApisPeruCom = _configuration["DocumentLookup:ApisPeruComToken"];
            string? tokenApiPeru = _configuration["DocumentLookup:ApiPeruToken"];

            if (tipoDocumento == "CE" && !string.IsNullOrWhiteSpace(tokenJsonPe))
            {
                try
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, "https://api.json.pe/api/ce");
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenJsonPe);
                    var payload = JsonSerializer.Serialize(new { ce = numeroDocumento });
                    request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

                    var response = await _httpClient.SendAsync(request);
                    if (response.IsSuccessStatusCode)
                    {
                        var content = await response.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(content);
                        var root = doc.RootElement;

                        if (root.TryGetProperty("success", out var succ) && succ.GetBoolean() && root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind != JsonValueKind.Null)
                        {
                            string nombres = dataEl.TryGetProperty("nombres", out var nProp) ? (nProp.GetString() ?? "") : "";
                            string apPaterno = dataEl.TryGetProperty("apellido_paterno", out var apProp) ? (apProp.GetString() ?? "") : "";
                            string apMaterno = dataEl.TryGetProperty("apellido_materno", out var amProp) ? (amProp.GetString() ?? "") : "";
                            string nombreCompleto = $"{nombres} {apPaterno} {apMaterno}".Trim().ToUpper();

                            if (!string.IsNullOrWhiteSpace(nombreCompleto))
                            {
                                var existingPassenger = await _context.Pasajeros
                                    .FirstOrDefaultAsync(p => p.TipoDocumento == "CE" && p.NumeroDocumento == numeroDocumento);

                                if (existingPassenger != null)
                                {
                                    if (existingPassenger.NombreCompleto != nombreCompleto)
                                    {
                                        existingPassenger.NombreCompleto = nombreCompleto;
                                        await _context.SaveChangesAsync();
                                    }
                                }
                                else
                                {
                                    _context.Pasajeros.Add(new Pasajero
                                    {
                                        TipoDocumento = "CE",
                                        NumeroDocumento = numeroDocumento,
                                        NombreCompleto = nombreCompleto
                                    });
                                    await _context.SaveChangesAsync();
                                }

                                return new LookupResult
                                {
                                    Success = true,
                                    TipoDocumento = "CE",
                                    Documento = numeroDocumento,
                                    NombreCompleto = nombreCompleto,
                                    Mensaje = "Datos verificados en Migraciones (Carnet de Extranjería) en tiempo real."
                                };
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DocumentLookupService] Error consultando json.pe CE: {ex.Message}");
                }
            }

            if (tipoDocumento == "DNI" && !string.IsNullOrWhiteSpace(tokenDecolecta))
            {
                try
                {
                    var reqDec = new HttpRequestMessage(HttpMethod.Get, $"https://api.decolecta.com/v1/reniec/dni?numero={numeroDocumento}");
                    reqDec.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenDecolecta.Trim());

                    var resDec = await _httpClient.SendAsync(reqDec);
                    if (resDec.IsSuccessStatusCode)
                    {
                        var json = await resDec.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        string nombreCompleto = "";
                        if (root.TryGetProperty("full_name", out var fnProp) && !string.IsNullOrWhiteSpace(fnProp.GetString()))
                        {
                            nombreCompleto = fnProp.GetString()!.Trim().ToUpper();
                        }
                        else
                        {
                            string nombres = root.TryGetProperty("first_name", out var nomP) ? (nomP.GetString() ?? "") : "";
                            string apPat = root.TryGetProperty("first_last_name", out var apP) ? (apP.GetString() ?? "") : "";
                            string apMat = root.TryGetProperty("second_last_name", out var amP) ? (amP.GetString() ?? "") : "";
                            nombreCompleto = $"{nombres} {apPat} {apMat}".Trim().ToUpper();
                        }

                        if (!string.IsNullOrWhiteSpace(nombreCompleto))
                        {
                            await GuardarEnPasajerosLocalAsync("DNI", numeroDocumento, nombreCompleto);
                            return new LookupResult
                            {
                                Success = true,
                                TipoDocumento = "DNI",
                                Documento = numeroDocumento,
                                NombreCompleto = nombreCompleto,
                                Mensaje = "Datos verificados en RENIEC en tiempo real."
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DocumentLookupService] Error consultando decolecta DNI: {ex.Message}");
                }
            }
            else if (tipoDocumento == "RUC" && !string.IsNullOrWhiteSpace(tokenDecolecta))
            {
                try
                {
                    var reqDec = new HttpRequestMessage(HttpMethod.Get, $"https://api.decolecta.com/v1/sunat/ruc?numero={numeroDocumento}");
                    reqDec.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenDecolecta.Trim());

                    var resDec = await _httpClient.SendAsync(reqDec);
                    if (resDec.IsSuccessStatusCode)
                    {
                        var json = await resDec.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        string razonSocial = root.TryGetProperty("razon_social", out var rzP) ? (rzP.GetString() ?? "") : "";
                        string direccion = root.TryGetProperty("direccion", out var dirP) ? (dirP.GetString() ?? "") : "";

                        if (!string.IsNullOrWhiteSpace(razonSocial))
                        {
                            return new LookupResult
                            {
                                Success = true,
                                TipoDocumento = "RUC",
                                Documento = numeroDocumento,
                                NombreCompleto = razonSocial.Trim().ToUpper(),
                                Direccion = direccion.Trim().ToUpper(),
                                Mensaje = "Datos verificados en SUNAT en tiempo real."
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DocumentLookupService] Error consultando decolecta RUC: {ex.Message}");
                }
            }

            if (tipoDocumento == "DNI" && !string.IsNullOrWhiteSpace(tokenApisPeruCom))
            {
                try
                {
                    var resAp = await _httpClient.GetAsync($"https://dniruc.apisperu.com/api/v1/dni/{numeroDocumento}?token={Uri.EscapeDataString(tokenApisPeruCom.Trim())}");
                    if (resAp.IsSuccessStatusCode)
                    {
                        var json = await resAp.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        string nombres = root.TryGetProperty("nombres", out var nomP) ? (nomP.GetString() ?? "") : "";
                        string apPat = root.TryGetProperty("apellidoPaterno", out var apP) ? (apP.GetString() ?? "") : "";
                        string apMat = root.TryGetProperty("apellidoMaterno", out var amP) ? (amP.GetString() ?? "") : "";
                        string nombreCompleto = $"{nombres} {apPat} {apMat}".Trim().ToUpper();

                        if (!string.IsNullOrWhiteSpace(nombreCompleto))
                        {
                            await GuardarEnPasajerosLocalAsync("DNI", numeroDocumento, nombreCompleto);
                            return new LookupResult
                            {
                                Success = true,
                                TipoDocumento = "DNI",
                                Documento = numeroDocumento,
                                NombreCompleto = nombreCompleto,
                                Mensaje = "Datos verificados en RENIEC en tiempo real."
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DocumentLookupService] Error consultando apisperu.com DNI: {ex.Message}");
                }
            }
            else if (tipoDocumento == "RUC" && !string.IsNullOrWhiteSpace(tokenApisPeruCom))
            {
                try
                {
                    var resAp = await _httpClient.GetAsync($"https://dniruc.apisperu.com/api/v1/ruc/{numeroDocumento}?token={Uri.EscapeDataString(tokenApisPeruCom.Trim())}");
                    if (resAp.IsSuccessStatusCode)
                    {
                        var json = await resAp.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        string razonSocial = root.TryGetProperty("razonSocial", out var rzP) ? (rzP.GetString() ?? "") : "";
                        string direccion = root.TryGetProperty("direccion", out var dirP) ? (dirP.GetString() ?? "") : "";

                        if (!string.IsNullOrWhiteSpace(razonSocial))
                        {
                            return new LookupResult
                            {
                                Success = true,
                                TipoDocumento = "RUC",
                                Documento = numeroDocumento,
                                NombreCompleto = razonSocial.Trim().ToUpper(),
                                Direccion = direccion.Trim().ToUpper(),
                                Mensaje = "Datos verificados en SUNAT en tiempo real."
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DocumentLookupService] Error consultando apisperu.com RUC: {ex.Message}");
                }
            }

            if (!string.IsNullOrWhiteSpace(tokenApiPeru))
            {
                if (tipoDocumento == "DNI")
                {
                    try
                    {
                        var request = new HttpRequestMessage(HttpMethod.Get, $"https://apiperu.dev/api/dni/{numeroDocumento}");
                        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenApiPeru);

                        var response = await _httpClient.SendAsync(request);
                        if (response.IsSuccessStatusCode)
                        {
                            var content = await response.Content.ReadAsStringAsync();
                            using var doc = JsonDocument.Parse(content);
                            var root = doc.RootElement;

                            if (root.TryGetProperty("success", out var succ) && succ.GetBoolean() && root.TryGetProperty("data", out var dataEl))
                            {
                                string nombreCompleto = "";
                                if (dataEl.TryGetProperty("nombre_completo", out var ncProp) && !string.IsNullOrWhiteSpace(ncProp.GetString()))
                                {
                                    nombreCompleto = ncProp.GetString()!.Trim().ToUpper();
                                }
                                else
                                {
                                    string nombres = dataEl.TryGetProperty("nombres", out var nProp) ? (nProp.GetString() ?? "") : "";
                                    string apPaterno = dataEl.TryGetProperty("apellido_paterno", out var apProp) ? (apProp.GetString() ?? "") : "";
                                    string apMaterno = dataEl.TryGetProperty("apellido_materno", out var amProp) ? (amProp.GetString() ?? "") : "";
                                    nombreCompleto = $"{nombres} {apPaterno} {apMaterno}".Trim().ToUpper();
                                }

                                if (!string.IsNullOrWhiteSpace(nombreCompleto))
                                {
                                    var existingPassenger = await _context.Pasajeros
                                        .FirstOrDefaultAsync(p => p.TipoDocumento == "DNI" && p.NumeroDocumento == numeroDocumento);

                                    if (existingPassenger != null)
                                    {
                                        if (existingPassenger.NombreCompleto != nombreCompleto)
                                        {
                                            existingPassenger.NombreCompleto = nombreCompleto;
                                            await _context.SaveChangesAsync();
                                        }
                                    }
                                    else
                                    {
                                        _context.Pasajeros.Add(new Pasajero
                                        {
                                            TipoDocumento = "DNI",
                                            NumeroDocumento = numeroDocumento,
                                            NombreCompleto = nombreCompleto
                                        });
                                        await _context.SaveChangesAsync();
                                    }

                                    return new LookupResult
                                    {
                                        Success = true,
                                        TipoDocumento = "DNI",
                                        Documento = numeroDocumento,
                                        NombreCompleto = nombreCompleto,
                                        Mensaje = "Datos verificados en RENIEC en tiempo real."
                                    };
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[DocumentLookupService] Error consultando apiperu.dev DNI: {ex.Message}");
                    }
                }
                else if (tipoDocumento == "RUC")
                {
                    try
                    {
                        var request = new HttpRequestMessage(HttpMethod.Get, $"https://apiperu.dev/api/ruc/{numeroDocumento}");
                        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenApiPeru);

                        var response = await _httpClient.SendAsync(request);
                        if (response.IsSuccessStatusCode)
                        {
                            var content = await response.Content.ReadAsStringAsync();
                            using var doc = JsonDocument.Parse(content);
                            var root = doc.RootElement;

                            if (root.TryGetProperty("success", out var succ) && succ.GetBoolean() && root.TryGetProperty("data", out var dataEl))
                            {
                                string razonSocial = dataEl.TryGetProperty("nombre_o_razon_social", out var rzProp) ? (rzProp.GetString() ?? "") : "";
                                string direccion = dataEl.TryGetProperty("direccion_completa", out var dcProp) 
                                    ? (dcProp.GetString() ?? "") 
                                    : (dataEl.TryGetProperty("direccion", out var dProp) ? (dProp.GetString() ?? "") : "");

                                if (!string.IsNullOrWhiteSpace(razonSocial))
                                {
                                    return new LookupResult
                                    {
                                        Success = true,
                                        TipoDocumento = "RUC",
                                        Documento = numeroDocumento,
                                        NombreCompleto = razonSocial.ToUpper(),
                                        Direccion = direccion.ToUpper(),
                                        Mensaje = "Datos verificados en SUNAT en tiempo real."
                                    };
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[DocumentLookupService] Error consultando apiperu.dev RUC: {ex.Message}");
                    }
                }
            }

            if (tipoDocumento == "DNI" && !string.IsNullOrWhiteSpace(tokenJsonPe))
            {
                try
                {
                    var reqJsonPe = new HttpRequestMessage(HttpMethod.Post, "https://api.json.pe/api/dni");
                    reqJsonPe.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenJsonPe);
                    var payloadDni = JsonSerializer.Serialize(new { dni = numeroDocumento });
                    reqJsonPe.Content = new StringContent(payloadDni, System.Text.Encoding.UTF8, "application/json");

                    var resJsonPe = await _httpClient.SendAsync(reqJsonPe);
                    if (resJsonPe.IsSuccessStatusCode)
                    {
                        var content = await resJsonPe.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(content);
                        var root = doc.RootElement;

                        if (root.TryGetProperty("success", out var succ) && succ.GetBoolean() && root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind != JsonValueKind.Null)
                        {
                            string nombreCompleto = "";
                            if (dataEl.TryGetProperty("nombre_completo", out var ncProp) && !string.IsNullOrWhiteSpace(ncProp.GetString()))
                            {
                                nombreCompleto = ncProp.GetString()!.Trim().ToUpper();
                            }
                            else
                            {
                                string nombres = dataEl.TryGetProperty("nombres", out var nProp) ? (nProp.GetString() ?? "") : "";
                                string apPat = dataEl.TryGetProperty("apellido_paterno", out var apProp) ? (apProp.GetString() ?? "") : "";
                                string apMat = dataEl.TryGetProperty("apellido_materno", out var amProp) ? (amProp.GetString() ?? "") : "";
                                nombreCompleto = $"{nombres} {apPat} {apMat}".Trim().ToUpper();
                            }

                            if (!string.IsNullOrWhiteSpace(nombreCompleto))
                            {
                                var existingPassenger = await _context.Pasajeros
                                    .FirstOrDefaultAsync(p => p.TipoDocumento == "DNI" && p.NumeroDocumento == numeroDocumento);

                                if (existingPassenger != null)
                                {
                                    if (existingPassenger.NombreCompleto != nombreCompleto)
                                    {
                                        existingPassenger.NombreCompleto = nombreCompleto;
                                        await _context.SaveChangesAsync();
                                    }
                                }
                                else
                                {
                                    _context.Pasajeros.Add(new Pasajero
                                    {
                                        TipoDocumento = "DNI",
                                        NumeroDocumento = numeroDocumento,
                                        NombreCompleto = nombreCompleto
                                    });
                                    await _context.SaveChangesAsync();
                                }

                                return new LookupResult
                                {
                                    Success = true,
                                    TipoDocumento = "DNI",
                                    Documento = numeroDocumento,
                                    NombreCompleto = nombreCompleto,
                                    Mensaje = "Datos verificados en RENIEC en tiempo real."
                                };
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DocumentLookupService] Error consultando json.pe DNI: {ex.Message}");
                }
            }

            var pasajeroDb = await _context.Pasajeros
                .FirstOrDefaultAsync(p => p.TipoDocumento == tipoDocumento && p.NumeroDocumento == numeroDocumento);

            if (pasajeroDb != null && !string.IsNullOrWhiteSpace(pasajeroDb.NombreCompleto))
            {
                return new LookupResult
                {
                    Success = true,
                    TipoDocumento = pasajeroDb.TipoDocumento,
                    Documento = pasajeroDb.NumeroDocumento,
                    NombreCompleto = pasajeroDb.NombreCompleto,
                    Direccion = string.Empty,
                    Mensaje = "Datos obtenidos del historial de pasajeros local."
                };
            }

            if (tipoDocumento == "DNI")
            {
                var encLocal = await _context.Encomiendas
                    .OrderByDescending(e => e.FechaRegistro)
                    .FirstOrDefaultAsync(e => e.DniDestinatario == numeroDocumento || e.DniRemitente == numeroDocumento);

                if (encLocal != null)
                {
                    string nombreLocal = encLocal.DniDestinatario == numeroDocumento
                        ? encLocal.NombreDestinatario
                        : encLocal.NombreRemitente;

                    if (!string.IsNullOrWhiteSpace(nombreLocal))
                    {
                        return new LookupResult
                        {
                            Success = true,
                            TipoDocumento = "DNI",
                            Documento = numeroDocumento,
                            NombreCompleto = nombreLocal.Trim().ToUpper(),
                            Direccion = string.Empty,
                            Mensaje = "Datos obtenidos del historial de encomiendas."
                        };
                    }
                }
            }

            string entidadNombre = tipoDocumento == "RUC" ? "SUNAT" : (tipoDocumento == "CE" ? "Migraciones" : "RENIEC");
            return new LookupResult
            {
                Success = false,
                TipoDocumento = tipoDocumento,
                Documento = numeroDocumento,
                Mensaje = $"No se encontró registro oficial en {entidadNombre} para el número {numeroDocumento}. Ingrese el nombre manualmente si es necesario."
            };
        }

        private async Task GuardarEnPasajerosLocalAsync(string tipoDocumento, string numeroDocumento, string nombreCompleto)
        {
            var existingPassenger = await _context.Pasajeros
                .FirstOrDefaultAsync(p => p.TipoDocumento == tipoDocumento && p.NumeroDocumento == numeroDocumento);

            if (existingPassenger != null)
            {
                if (existingPassenger.NombreCompleto != nombreCompleto)
                {
                    existingPassenger.NombreCompleto = nombreCompleto;
                    await _context.SaveChangesAsync();
                }
            }
            else
            {
                _context.Pasajeros.Add(new Pasajero
                {
                    TipoDocumento = tipoDocumento,
                    NumeroDocumento = numeroDocumento,
                    NombreCompleto = nombreCompleto
                });
                await _context.SaveChangesAsync();
            }
        }
    }
}
