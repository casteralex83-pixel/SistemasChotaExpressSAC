using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace SistemaChotaExpress.Models
{
    public class Encomienda
    {
        [Key]
        public int Id_Encomienda { get; set; }

        [ValidateNever]
        [StringLength(20)]
        public string CodigoSeguimiento { get; set; } = string.Empty;

        [Required(ErrorMessage = "El nombre del remitente es obligatorio")]
        [StringLength(100)]
        [Display(Name = "Nombre del Remitente")]
        public string NombreRemitente { get; set; } = string.Empty;

        [StringLength(15)]
        [Display(Name = "DNI del Remitente")]
        public string? DniRemitente { get; set; }

        [StringLength(15)]
        [Display(Name = "RUC del Remitente (Opcional)")]
        public string? RucRemitente { get; set; }

        [StringLength(15)]
        [Display(Name = "Teléfono del Remitente")]
        public string? TelefonoRemitente { get; set; }

        [Required(ErrorMessage = "El nombre del destinatario es obligatorio")]
        [StringLength(100)]
        [Display(Name = "Nombre del Destinatario")]
        public string NombreDestinatario { get; set; } = string.Empty;

        [StringLength(15)]
        [Display(Name = "DNI del Destinatario")]
        public string? DniDestinatario { get; set; }

        [StringLength(15)]
        [Display(Name = "RUC del Destinatario (Opcional)")]
        public string? RucDestinatario { get; set; }

        [StringLength(15)]
        [Display(Name = "Teléfono del Destinatario")]
        public string? TelefonoDestinatario { get; set; }

        [Required(ErrorMessage = "La descripción del contenido es obligatoria")]
        [StringLength(200)]
        [Display(Name = "Descripción del contenido")]
        public string Descripcion { get; set; } = string.Empty;

        [Range(0.1, 999.9, ErrorMessage = "El peso debe ser mayor a 0")]
        [Column(TypeName = "decimal(8,2)")]
        [Display(Name = "Peso (kg)")]
        public decimal? PesoKg { get; set; }

        [Range(1, 999, ErrorMessage = "La cantidad de paquetes debe ser al menos 1")]
        [Display(Name = "Cantidad de paquetes")]
        public int CantidadPaquetes { get; set; } = 1;

        [Required(ErrorMessage = "El precio de envío es obligatorio")]
        [Range(0.01, 9999.99, ErrorMessage = "El precio debe ser mayor a 0")]
        [Column(TypeName = "decimal(10,2)")]
        [Display(Name = "Precio del envío (S/)")]
        public decimal PrecioEnvio { get; set; }

        [StringLength(20)]
        [Display(Name = "Clave de Envío / Recojo")]
        public string? ClaveEnvio { get; set; }

        [StringLength(30)]
        [Display(Name = "Método de Pago")]
        public string MetodoPago { get; set; } = "Efectivo";

        [Display(Name = "Ruta de envío")]
        public int? Id_Ruta { get; set; }
        [ForeignKey("Id_Ruta")]
        [ValidateNever]
        public virtual Ruta? ObjetoRuta { get; set; }

        [StringLength(50)]
        [Display(Name = "Hora de Salida")]
        public string? TurnoSalida { get; set; }

        [StringLength(100)]
        [Display(Name = "Conductor / Chofer")]
        public string? NombreConductor { get; set; }

        [ValidateNever]
        [StringLength(20)]
        public string Estado { get; set; } = "Registrado";

        [StringLength(80)]
        [Display(Name = "Oficina Actual")]
        public string? OficinaActual { get; set; }

        public DateTime? FechaLlegadaOficina { get; set; }

        [StringLength(20)]
        [Display(Name = "DNI Validado en Entrega")]
        public string? DniEntregaValidado { get; set; }

        [StringLength(100)]
        [Display(Name = "Entregado por")]
        public string? UsuarioEntrega { get; set; }

        [StringLength(30)]
        [Display(Name = "Constancia de Entrega")]
        public string? CodigoConstanciaEntrega { get; set; }

        [Display(Name = "Evidencia Fotográfica de Entrega")]
        public string? EvidenciaEntregaFoto { get; set; }

        [StringLength(300)]
        [Display(Name = "Observaciones")]
        public string? Observaciones { get; set; }

        public DateTime FechaRegistro { get; set; } = DateTime.Now;
        public DateTime? FechaEntrega { get; set; }

        public int? Id_Usuario { get; set; }
        [ForeignKey("Id_Usuario")]
        [ValidateNever]
        public virtual Usuario? UsuarioRegistro { get; set; }

        [NotMapped]
        public string TipoComprobante
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Observaciones) && Observaciones.Contains("[COMPROBANTE:"))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(Observaciones, @"\[COMPROBANTE:\s*([^\]]+)\]");
                    if (match.Success) return match.Groups[1].Value.Trim();
                }
                if (!string.IsNullOrWhiteSpace(RucRemitente)) return "Factura";
                return "Boleta";
            }
        }

        [NotMapped]
        public string ObservacionesLimpias
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Observaciones)) return "";
                return System.Text.RegularExpressions.Regex.Replace(Observaciones, @"\[COMPROBANTE:\s*[^\]]+\]", "").Trim();
            }
        }

        [NotMapped]
        public string NumeroComprobante
        {
            get
            {
                string serie = TipoComprobante.Equals("Factura", StringComparison.OrdinalIgnoreCase) ? "F001" :
                               TipoComprobante.Equals("Ticket", StringComparison.OrdinalIgnoreCase) ? "TCK1" : "B001";
                return $"{serie}-{Id_Encomienda:D6}";
            }
        }

        [NotMapped]
        public decimal Subtotal => Math.Round(PrecioEnvio / 1.18m, 2);

        [NotMapped]
        public decimal Igv => Math.Round(PrecioEnvio - Subtotal, 2);
    }
}
