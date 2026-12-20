locals {
  dns_records_set = toset([
    "fluxpay.razumovsky.me",
    "fluxpay-grafana.razumovsky.me",
    "fluxpay-prometheus.razumovsky.me",
    "fluxpay-alertmanager.razumovsky.me",
    "fluxpay-rabbitmq.razumovsky.me",
    "fluxpay-pgadmin.razumovsky.me"
  ])
}

resource "cloudflare_dns_record" "fluxpay_urls" {
  for_each = local.dns_records_set
  zone_id  = var.cloudflare_zone_id
  name     = each.value
  type     = "A"
  content  = var.traefik_public_ip
  ttl      = 1
  proxied  = false

  lifecycle {
    precondition {
      condition     = var.traefik_public_ip != null
      error_message = "Provide the current Traefik public IPv4 address before creating or updating DNS records."
    }
  }
}
