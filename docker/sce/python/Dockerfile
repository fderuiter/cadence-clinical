FROM python:3.14-slim@sha256:9aaa474097d094040649f2162a627c0049b408f52138d980916788d80f04802f AS builder

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        build-essential=12.12 \
    && rm -rf /var/lib/apt/lists/* \
    && pip install --no-cache-dir --target /opt/sce-site-packages \
        pandas==3.1.1 \
        numpy==2.5.5 \
        scipy==1.18.1 \
        polars==2.1.0 \
        scikit-learn==1.9.1 \
        statsmodels==0.15.0 \
        matplotlib==3.11.2 \
        seaborn==0.13.2

FROM python:3.14-slim@sha256:9aaa474097d094040649f2162a627c0049b408f52138d980916788d80f04802f

LABEL maintainer="Cadence Clinical Platform Team <dev@cadence.clinical>"
LABEL description="GxP-validated statistical computing execution base image for Python"
LABEL version="2026.1"

RUN apt-get update \
    && apt-get install -y --only-upgrade --no-install-recommends \
        libc-bin=2.41-12+deb13u6 \
        libc6=2.41-12+deb13u6 \
        libssl3t64=3.5.10-1~deb13u1 \
        libzstd1=1.5.7+dfsg-1+deb13u1 \
        login.defs=1:4.17.4-2+deb13u1 \
        openssl=3.5.10-1~deb13u1 \
        openssl-provider-legacy=3.5.10-1~deb13u1 \
        passwd=1:4.17.4-2+deb13u1 \
        zlib1g=1:1.3.dfsg+really1.3.1-1+deb13u1 \
    && apt-get install -y --no-install-recommends \
        libgomp1=14.2.0-19 \
    && rm -rf /var/lib/apt/lists/* \
    && python3 -m pip uninstall -y pip \
    && rm -rf \
        /usr/local/lib/python3.14/site-packages/setuptools* \
        /usr/local/lib/python3.14/site-packages/wheel* \
        /usr/local/bin/pip* \
    && groupadd --system --gid 10001 sce \
    && useradd --system --uid 10001 --gid sce --create-home --home-dir /home/sce --shell /usr/sbin/nologin sce \
    && mkdir -p /workspace \
    && chown -R sce:sce /workspace

COPY --from=builder /opt/sce-site-packages /usr/local/lib/python3.14/site-packages/

ENV MPLCONFIGDIR=/tmp/matplotlib
WORKDIR /workspace
USER sce
CMD ["python3"]
