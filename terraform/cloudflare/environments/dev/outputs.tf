output "dns_records" {
  description = "Managed application DNS records."
  value       = local.dns_records_set
}
