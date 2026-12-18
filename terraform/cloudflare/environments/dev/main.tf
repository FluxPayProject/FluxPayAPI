moved {
  # Match the address stored in state before the DNS record rename.
  from = cloudflare_dns_record.application["auth-eventtriangle"]
  to   = cloudflare_dns_record.application
}

resource "cloudflare_dns_record" "application" {
  zone_id = var.cloudflare_zone_id
  name    = "fluxpay.razumovsky.me"
  type    = "A"
  content = var.traefik_public_ip
  ttl     = 1
  proxied = false

  lifecycle {
    precondition {
      condition     = var.traefik_public_ip != null
      error_message = "Provide the current Traefik public IPv4 address before creating or updating DNS records."
    }
  }
}

resource "cloudflare_dns_record" "monitoring" {
  for_each = toset([
    "fluxpay-grafana.razumovsky.me",
    "fluxpay-prometheus.razumovsky.me",
    "fluxpay-alertmanager.razumovsky.me",
  ])

  zone_id = var.cloudflare_zone_id
  name    = each.value
  type    = "A"
  content = var.traefik_public_ip
  ttl     = 1
  proxied = false

  lifecycle {
    precondition {
      condition     = var.traefik_public_ip != null
      error_message = "Provide the current Traefik public IPv4 address before creating or updating DNS records."
    }
  }
}
